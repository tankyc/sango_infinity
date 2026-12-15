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
        /// 进入撤退命令：关闭上下文菜单，并对部队设置
        /// 「移动到所属城市」的移动任务。
        ///
        /// 注意：这里只负责设置任务，具体执行放在 <see cref="Update"/> 中，
        /// 与其它行动命令保持一致，避免在 Push 的 OnEnter 阶段同步调用 Done。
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
