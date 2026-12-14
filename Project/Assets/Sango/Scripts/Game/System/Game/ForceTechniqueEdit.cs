using Sango.Core.Player;
using Sango.UI;

namespace Sango.Core
{
    /// <summary>
    /// 势力技巧编辑系统：编辑器里修改某个势力已掌握的技巧（window_edit_force_technique）。
    ///
    /// 【为什么用 GameSystem 而不是直接开窗口】
    /// 与 <see cref="ForceTechniqueInformation"/> 一致：Push / Back 的进出栈约定、
    /// ESC/右键返回、父窗口隐藏与恢复都由系统栈统一处理。
    /// 打开技巧编辑时父窗口（势力编辑）会走 OnExit 隐藏，返回时走 OnBack 恢复。
    ///
    /// 【与原版的关系】Open311 没有可对齐的技巧编辑界面（技巧表绘制在 exe 内部），
    /// 本系统是项目自研的编辑器功能，技巧数据仍走 <see cref="Force.GainTechnique"/> /
    /// <see cref="Force.RemoveTechnique"/>，保证运行期列表、存档字段与被动效果一致。
    ///
    /// 【提交时机】窗口里点技巧只改**快照**，点「确定」才调用上面的两个接口写回势力；
    /// 「取消 / ESC / 右键」直接丢弃快照。因此本系统的 HandleEvent 与 Cancel 都是纯退出，
    /// 不做任何数据提交（提交由 <see cref="UIForceEditTechnique"/> 的确定按钮负责）。
    /// </summary>
    [GameSystem]
    public class ForceTechniqueEdit : GameSystem
    {
        /// <summary>要编辑的势力</summary>
        public Force Target;

        /// <summary>窗口预制体名</summary>
        protected string windowName = "window_edit_force_technique";

        /// <summary>
        /// 打开技巧编辑窗口。
        /// </summary>
        /// <param name="target">目标势力（null 时直接拒绝，避免窗口显示空数据）</param>
        public void Start(Force target)
        {
            if (target == null)
            {
                Sango.Log.Warning("技巧编辑：目标势力为空，忽略本次打开");
                return;
            }
            Target = target;
            Push();
        }

        /// <summary>注册系统名</summary>
        public override void Init()
        {
            Name = "技巧编辑";
        }

        /// <summary>进入系统：打开窗口</summary>
        public override void OnEnter()
        {
            Window.Instance.Open(windowName, this);
        }

        /// <summary>从子界面返回：重新显示窗口</summary>
        public override void OnBack(ICommandEvent whoGone)
        {
            Window.Instance.SetVisible(windowName, true);
        }

        /// <summary>离开系统：隐藏窗口（保留实例，窗口池复用）</summary>
        public override void OnExit()
        {
            Window.Instance.SetVisible(windowName, false);
        }

        /// <summary>系统销毁：真正关闭窗口</summary>
        public override void OnDestroy()
        {
            Window.Instance.Close(windowName);
        }

        /// <summary>取消 / 右键：返回上一层</summary>
        public override void HandleEvent(CommandEventType eventType, Cell cell, UnityEngine.Vector3 clickPosition, bool isOverUI)
        {
            switch (eventType)
            {
                case CommandEventType.Cancel:
                case CommandEventType.RClick:
                    Back();
                    break;
            }
        }
    }
}
