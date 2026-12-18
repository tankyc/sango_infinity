using Sango.Core.Player;
using Sango.UI;
using System.Collections.Generic;
using UnityEngine;

namespace Sango.Core
{
    /// <summary>
    /// 势力编辑系统 - 打开势力编辑窗口(window_edit_force)
    ///
    /// 【当前职责】编辑器里修改势力的爵位、国号、技巧点数与已掌握技巧。
    /// 左侧势力列表与势力情报窗口同一口径（存活 + 普通势力，见
    /// <see cref="ForceInformation.GetAliveNormalForces"/>），
    /// 因此切势力时不会出现"情报里看得到、编辑里选不中"的情况。
    ///
    /// 【进出栈约定】与 ForceInformation 一致：
    /// Push 打开 → OnEnter 开窗；子选择器（爵位/国号/技巧）压栈时本系统 OnExit 隐藏父窗口；
    /// 子选择器 Back 时本系统 OnBack 恢复父窗口并 Refresh()，把子界面的修改反映到界面上。
    ///
    /// 关联窗口: window_edit_force
    /// </summary>
    [GameSystem]
    public class ForceEdit : GameSystem
    {
        bool previousFogBypass;
        /// <summary>
        /// 目标势力（可在左侧列表切换）
        /// </summary>
        public Force Target { get; private set; }

        /// <summary>
        /// 左侧列表数据源（存活 + 普通势力）
        /// </summary>
        public List<SangoObject> all_objects = new List<SangoObject>();

        /// <summary>
        /// 窗口名称 - 势力编辑窗口
        /// </summary>
        protected string windowName = "window_edit_force";

        /// <summary>
        /// 爵位选择器返回后是否需要继续打开国号选择器。
        ///
        /// 【为什么用标记而不是在爵位回调里直接开】爵位与国号选择器共用
        /// window_object_selector，爵位选择的流程是「OnSure → 回调 → Back() 退栈」，
        /// 退栈时 TitleSelectSystem.OnDestroy 会关闭该窗口。
        /// 在回调里直接 Push 国号选择器，刚打开的窗口会被紧接着的 Close 关掉；
        /// 因此由 <see cref="OnBack"/>（爵位选择器真正退栈之后）来开。
        /// </summary>
        public bool pendingNationSelect;

        /// <summary>
        /// 启动势力编辑 - 传入目标势力并进入编辑状态。
        /// 目标不在候选列表时退回列表第一个（避免左侧列表选不中、右侧却显示别的势力）。
        /// </summary>
        /// <param name="target">需要编辑的势力</param>
        public void Start(Force target)
        {
            all_objects = ForceInformation.GetAliveNormalForces();

            if (target == null || !target.IsAlive || !target.IsNormal)
            {
                target = all_objects.Count > 0 ? all_objects[0] as Force : null;
            }

            Target = target;
            // 清掉上一次残留的「选完爵位接着选国号」标记，避免下次打开时莫名弹出选择器
            pendingNationSelect = false;
            Push();
        }

        /// <summary>
        /// 切换当前编辑目标（由左侧势力列表回调）。
        /// </summary>
        /// <param name="target">新的目标势力</param>
        public void SetTarget(Force target)
        {
            Target = target;
        }

        /// <summary>
        /// 请求在爵位选择器返回后继续打开国号选择器。
        /// 由 <see cref="UIForceEdit"/> 在选到「王 / 皇帝」时调用。
        /// </summary>
        public void RequestNationSelect()
        {
            pendingNationSelect = true;
        }

        /// <summary>
        /// 刷新编辑窗口（子选择器返回后调用）。
        /// 窗口可能尚未创建/已被池回收，这里全部做空判断，失败只记日志不影响流程。
        /// </summary>
        public void RefreshWindow()
        {
            Window.WindowInterface win = Window.Instance.GetWindow(windowName);
            if (win == null || win.ugui_instance == null)
                return;
            win.Refresh();
        }

        /// <summary>
        /// 初始化系统
        /// </summary>
        public override void Init()
        {
            Name = "势力编辑";
        }

        /// <summary>
        /// 进入编辑状态 - 打开势力编辑窗口
        /// </summary>
        public override void OnEnter()
        {
            // 传系统本身：窗口需要 all_objects（左侧列表）与 Target（当前编辑对象）
            previousFogBypass = FogIntel.IsEditorBypass;
            FogIntel.IsEditorBypass = true;
            try
            {
                Window.Instance.Open(windowName, this);
            }
            catch
            {
                FogIntel.IsEditorBypass = previousFogBypass;
                throw;
            }
        }

        /// <summary>
        /// 子命令返回时恢复窗口可见，并刷新界面。
        /// 爵位/国号/技巧三个选择器都压在系统栈上，返回时它们的修改需要通过 Refresh 落到界面。
        ///
        /// 另外：如果刚才选的是「王 / 皇帝」这一档爵位（<see cref="pendingNationSelect"/>），
        /// 这里接着打开国号选择器 —— 必须等爵位选择器退栈（共享窗口已关）之后再开。
        /// </summary>
        /// <param name="whoGone">返回的命令</param>
        public override void OnBack(ICommandEvent whoGone)
        {
            Window.Instance.SetVisible(windowName, true);
            RefreshWindow();

            if (pendingNationSelect)
            {
                pendingNationSelect = false;
                Window.WindowInterface win = Window.Instance.GetWindow(windowName);
                UIForceEdit ui = win != null ? win.ugui_instance as UIForceEdit : null;
                if (ui != null)
                    ui.OpenNationSelectForCurrentTarget();
            }
        }

        /// <summary>
        /// 退出编辑状态 - 隐藏势力编辑窗口
        /// </summary>
        public override void OnExit()
        {
            Window.Instance.SetVisible(windowName, false);
        }

        /// <summary>
        /// 销毁系统 - 关闭势力编辑窗口
        /// </summary>
        public override void OnDestroy()
        {
            FogIntel.IsEditorBypass = previousFogBypass;
            Window.Instance.Close(windowName);
        }

        /// <summary>
        /// 处理输入事件 - 取消/右键返回
        /// </summary>
        /// <param name="eventType">事件类型</param>
        /// <param name="cell">格子</param>
        /// <param name="clickPosition">点击位置</param>
        /// <param name="isOverUI">是否在UI上</param>
        public override void HandleEvent(CommandEventType eventType, Cell cell, UnityEngine.Vector3 clickPosition, bool isOverUI)
        {
            if (eventType == CommandEventType.Cancel || eventType == CommandEventType.RClick)
            {
                // 数值输入器（window_calculator，技巧点数用）打开时不响应返回，
                // 否则会连同编辑窗口一起退出，留下一个悬空的输入器（与 CityEdit 同处理）
                if (Window.Instance != null && Window.Instance.IsOpen("window_calculator"))
                    return;
                Back();
            }
        }

        /// <summary>
        /// 获取当前编辑的剧本
        /// </summary>
        /// <returns>剧本编辑系统中的剧本</returns>
        private Scenario GetScenario()
        {
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            return edit != null ? edit.Scenario : null;
        }

        /// <summary>
        /// 设置势力的旗帜颜色
        /// </summary>
        /// <param name="flag">新的旗帜</param>
        public void SetFlag(Flag flag)
        {
            if (Target == null || flag == null)
            {
                return;
            }
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            if (edit != null)
            {
                edit.SetForceFlag(Target, flag);
            }
        }

        /// <summary>
        /// 将无势力的城市分配给目标势力(归入主军团)
        /// </summary>
        /// <param name="city">要分配的城市</param>
        public void AssignCity(City city)
        {
            if (Target == null || city == null)
            {
                return;
            }
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            if (edit != null)
            {
                edit.AssignCityToForce(Target, city);
            }
        }

        /// <summary>
        /// 将城市从目标势力中移除(去势力化)
        /// </summary>
        /// <param name="city">要移除的城市</param>
        public void RemoveCity(City city)
        {
            if (Target == null || city == null)
            {
                return;
            }
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            if (edit != null)
            {
                edit.RemoveCityFromForce(Target, city);
            }
        }

        /// <summary>
        /// 获取目标势力的主军团
        /// </summary>
        /// <returns>主军团</returns>
        public Corps GetMainCorps()
        {
            if (Target == null)
            {
                return null;
            }
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            return edit != null ? edit.GetMainCorps(Target) : null;
        }
    }
}
