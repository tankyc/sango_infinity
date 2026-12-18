/*
 * 文件名：TroopActionMove.cs
 * 描述：玩家部队指令 —— 纯移动（行动前可多次移动直到移动力耗尽，不消耗本回合行动权）。
 */

using System.Collections.Generic;
using Sango.UI;
using ContextMenu = Sango.UI.ContextMenu;

namespace Sango.Core.Player
{
    [GameSystem]
    public class TroopActionMove : TroopActionBase
    {
        public TroopActionMove()
        {
            customMenuName = "移动";
            customMenuOrder = -10;
        }

        /// <summary>仅可再移动状态下同样允许执行“移动”。</summary>
        protected override bool AllowWhenMoveOnly => true;

        public override bool IsValid =>
            TargetTroop != null && TargetTroop.IsAlive && ActionCell != null && ActionCell != TargetTroop.cell;

        protected override void OnTroopActionContextMenuShow(IContextMenuData menuData, Troop troop, Cell actionCell)
        {
            if (troop == null || !troop.IsAlive || actionCell == null || actionCell == troop.cell)
                return;

            if (troop.BelongForce != null && troop.BelongForce.IsPlayer && troop.BelongForce == Scenario.Cur.CurRunForce)
            {
                TargetTroop = troop;
                ActionCell = actionCell;
                menuData.Add(customMenuName, customMenuOrder, actionCell, OnClickMenuItem, IsValid);
            }
        }

        public override void OnEnter()
        {
            base.OnEnter();
            ContextMenu.CloseAll();
            TroopActionMenu actionMenu = GameSystem.GetSystem<TroopActionMenu>();
            if (actionMenu != null)
            {
                actionMenu.ClearShowSpellRange();
                actionMenu.troopRender?.Clear();
            }
            TroopSystem troopSystem = GameSystem.GetSystem<TroopSystem>();
            troopSystem?.ClearShowMovePath();
            troopSystem?.ClearShowMoveRange();

            List<Cell> movePath = troopSystem != null ? troopSystem.movePath : null;
            if (movePath == null || movePath.Count <= 1)
            {
                Done();
                return;
            }

            GameMedia.Instance.PlayPersonSay(TargetTroop.Leader, GameRandom.Chance(50) ? 2656 : 2670);

            PlayerTroopMoveRunner.StartMove(TargetTroop, movePath, reached =>
            {
                if (TargetTroop != null && TargetTroop.IsAlive)
                {
                    TargetTroop.MoveRange.Clear();
                    // 仅再移动状态下若剩余移动力已不足以再走任何一格，直接收尾结束回合行动。
                    if (TargetTroop.moveOnly)
                    {
                        Scenario.Cur?.Map?.GetMoveRange(TargetTroop, TargetTroop.MoveRange);
                        if (TargetTroop.MoveRange.Count <= 1)
                        {
                            TargetTroop.ActionOverCount = 0;
                            TargetTroop.MoveRefundCount = 0;
                            TargetTroop.moveOnly = false;
                            TargetTroop.isExtraAction = false;
                            TargetTroop.ActionOver = true;
                        }
                    }
                    TargetTroop.Render?.UpdateRender();
                }
                Done();
            });
        }

        public override void OnDestroy()
        {
            ContextMenu.CloseAll();
        }
    }
}
