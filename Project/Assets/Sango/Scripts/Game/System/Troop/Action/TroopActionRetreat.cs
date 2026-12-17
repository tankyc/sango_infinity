using Sango.Render;
using Sango.UI;

namespace Sango.Core.Player
{
    /// <summary>
    /// 部队行动命令：撤退。
    ///
    /// 【功能】在部队行动菜单（<see cref="TroopActionMenu"/>）中提供「撤退」命令：
    ///   1. 选择后把该部队的任务设置为「移动到所属城市」
    ///      （<see cref="MissionType.TroopMovetoCity"/>，目标为 <see cref="Troop.BelongCity"/>）；
    ///   2. 当前回合立即执行一次该任务（与 <see cref="TroopInteractiveMoveToCity"/> 同一套
    ///      SetMission + DoAI 执行流程），本次行动结束后结束该部队的回合行动。
    ///
    /// 【任务保持】与委任移动一致，执行完当前回合的一步后任务保留在部队上，
    /// 后续回合继续沿该任务向所属城市移动，抵达后由 <see cref="TroopMovetoCity.DoAI"/>
    /// 执行进城结算（<see cref="Troop.EnterCity"/>）。
    ///
    /// 【自动映射】<see cref="Troop.SetMission"/> 会在部队属于玩家第一军团时
    /// 自动把 TroopMovetoCity 映射为 PlayerTroopMovetoCity，
    /// 因此这里无需关心委任部队与普通部队的差异。
    ///
    /// 【二次确认】点击「撤退」菜单项后不会立刻清空任务或开始移动，
    /// 由重写的 <see cref="Start"/> 先弹出确认对话框：
    ///   · 点「确定」并通过再次校验 → 才真正启动命令、设置撤退任务；
    ///   · 点「取消」或外部关闭对话框 → 不改变部队原任务，不消耗行动，
    ///     也不会进入命令链，避免命令挂在等待确认的状态上。
    /// </summary>
    [GameSystem]
    public class TroopActionRetreat : TroopActionBase
    {
        /// <summary>
        /// 构造函数：注册菜单显示名与排序。
        /// 排序放在修补（40）之后、取消（99999）之前。
        /// </summary>
        public TroopActionRetreat()
        {
            customMenuName = "撤退";
            customMenuOrder = 50;
        }

        /// <summary>
        /// 命令是否可用。
        ///
        /// 需要满足：
        ///   1. 部队存在且存活；
        ///   2. 存在所属城市（BelongCity）；
        ///   3. 所属城市仍与部队属于同一势力（城市未被攻陷 / 未易主）。
        /// 不满足时菜单项仍会显示但置灰不可点击。
        /// </summary>
        public override bool IsValid
        {
            get
            {
                if (TargetTroop == null || !TargetTroop.IsAlive)
                    return false;

                City belongCity = TargetTroop.BelongCity;
                if (belongCity == null)
                    return false;

                // 所属城已易主 / 失效时不再提供撤退，避免设置一个立刻被判定完成的任务
                return belongCity.IsSameForce(TargetTroop);
            }
        }

        /// <summary>
        /// 启动撤退命令（带二次确认）。
        ///
        /// 【流程】
        ///   1. 立即关闭右键菜单；
        ///   2. 校验部队与所属城市仍然有效；
        ///   3. 弹出 <see cref="GameDialog.DialogStyle.Normal"/> 确认框；
        ///   4. 玩家点「确定」后再次校验，确认有效才调用
        ///      <see cref="TroopActionBase.Start"/> 进入原有命令流程。
        ///
        /// 【为什么不在 OnEnter 里弹确认】
        /// 基类 Start 会在推送命令前调用 <c>troop.ClearMission()</c>，
        /// 若先 Start 再在 OnEnter 里等待确认，玩家取消时原任务已被清空；
        /// 而且命令一旦进入 GameSystem 栈，若确认窗口创建失败导致回调丢失，
        /// 命令会一直停在等待确认状态无法退出。把确认放在 Start 最前面，
        /// 取消或窗口异常时都不会改变部队状态，也不会留下卡住的命令。
        ///
        /// 【防御】
        /// 弹窗显示期间部队可能阵亡、所属城可能易主或被读档替换，
        /// 因此确认回调内会再校验一次，失效时直接放弃执行。
        /// </summary>
        public override void Start(Troop troop, Cell actionCell)
        {
            // 关闭右键菜单：菜单项点击后不会自动隐藏
            ContextMenu.CloseAll();

            // 菜单弹出到点击之间可能发生状态变化，先做一次与 IsValid 相同的校验
            City belongCity = troop != null ? troop.BelongCity : null;
            if (troop == null || !troop.IsAlive || belongCity == null || !belongCity.IsSameForce(troop))
                return;

            // 确认文案沿用部队交互命令的中文风格：包含部队名与目标城市名
            string content = string.Format("确定让{0}撤退回{1}吗？", troop.ColorName, belongCity.ColorName);

            GameDialog.Instance.Open(
                GameDialog.DialogStyle.Normal,
                content,
                () =>
                {
                    // 弹窗期间状态可能已失效，确认时重新校验部队与所属城归属
                    City city = troop != null ? troop.BelongCity : null;
                    if (troop == null || !troop.IsAlive || city == null || !city.IsSameForce(troop))
                        return;

                    // 走基类 Start 进入原有执行流程：
                    // 这里特意调用 base.Start 而不是本重写，避免再次弹出确认框
                    base.Start(troop, actionCell);
                },
                cancelAction: null);
        }

        /// <summary>
        /// 进入撤退命令：关闭上下文菜单，并对部队设置
        /// 「移动到所属城市」的移动任务。
        ///
        /// 注意：这里只负责设置任务，具体执行放在 <see cref="Update"/> 中，
        /// 与其它行动命令保持一致，避免在 Push 的 OnEnter 阶段同步调用 Done。
        /// 本方法只会在 <see cref="Start"/> 的确认回调通过后被调用。
        /// </summary>
        public override void OnEnter()
        {
            base.OnEnter();

            // 关闭点击行动格时弹出的命令菜单
            ContextMenu.CloseAll();

            Troop troop = TargetTroop;
            City belongCity = troop != null ? troop.BelongCity : null;

            // 防御：部队或所属城在菜单弹出到执行之间发生失效（阵亡 / 城陷 / 读档等）
            if (troop == null || !troop.IsAlive || belongCity == null || !belongCity.IsSameForce(troop))
            {
                Done();
                return;
            }

            // 设置移动命令：目标为所属城市。
            // SetMission 内部会自动处理委任部队的 PlayerTroopMovetoCity 映射。
            troop.SetMission(MissionType.TroopMovetoCity, belongCity.Id);
            troop.Render?.UpdateRender();
        }

        /// <summary>
        /// 每帧推进：当前回合立即执行一次撤退移动任务。
        ///
        /// <see cref="Troop.DoAI(Scenario)"/> 在移动动画尚未播完时会返回 false，
        /// 此时保持当前命令并在后续帧继续调用；返回 true 表示本次行动已完成，
        /// 置 ActionOver 并结束整个命令链。
        /// 该流程与 TroopInteractiveMoveToCity 的 Update/OnAIDone 完全一致。
        /// </summary>
        public override void Update()
        {
            base.Update();

            // 部队阵亡 / 已行动完成（例如被事件结束）时直接收尾
            if (TargetTroop == null || !TargetTroop.IsAlive || TargetTroop.ActionOver)
            {
                Done();
                return;
            }

            // 执行一次任务行动；移动动画期间返回 false，下一帧继续推进
            if (!TargetTroop.DoAI(Scenario.Cur))
                return;

            OnAIDone();
        }

        /// <summary>
        /// 本次撤退行动执行完成：结束部队本回合行动并关闭命令链。
        /// </summary>
        public void OnAIDone()
        {
            TargetTroop.ActionOver = true;
            TargetTroop.Render?.UpdateRender();
            Done();
        }

        /// <summary>
        /// 命令执行期间不响应地图点击 / 取消，等待当前回合的移动执行完毕。
        /// </summary>
        public override void HandleEvent(CommandEventType eventType, Cell cell, UnityEngine.Vector3 clickPosition, bool isOverUI)
        {
        }
    }
}
