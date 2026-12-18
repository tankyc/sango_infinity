/*
 * 文件名：PlayerTroopMoveRunner.cs
 * 描述：玩家部队逐格步进移动执行器 —— 累计移动消耗、实时视野校验、首次发现隐藏单位立即停止。
 * 注意：仅用于玩家手动操作部队，AI 部队移动逻辑保持不变。
 */

using System;
using System.Collections.Generic;
using Sango.Render;

namespace Sango.Core.Player
{
    /// <summary>
    /// 玩家部队逐步移动协调器。
    /// 一次只向 <see cref="RenderEvent"/> 排入一格移动事件，每步落地后即时检查迷雾发现、
    /// 真实通行性与真实 ZOC，确保在发现隐藏单位的当格立刻停步并将控制权还给玩家。
    /// </summary>
    public static class PlayerTroopMoveRunner
    {
        /// <summary>
        /// 按给定路径逐步移动玩家部队。
        /// </summary>
        /// <param name="troop">玩家部队</param>
        /// <param name="sourcePath">寻路得到的格序列（含起点与终点）</param>
        /// <param name="onFinished">
        /// 完成回调：<c>true</c> 表示完整抵达终点且未遭遇隐藏单位阻断；
        /// <c>false</c> 表示途中发现隐藏单位/阻挡/阵亡而提前停止，调用方应保持 <c>ActionOver == false</c>。
        /// </param>
        /// <param name="allowBuildingFinal">终点是否允许停驻在建筑格上（仅己方城池入城为 true）</param>
        public static void StartMove(Troop troop, List<Cell> sourcePath, Action<bool> onFinished, bool allowBuildingFinal = false)
        {
            if (troop == null || !troop.IsAlive)
            {
                onFinished?.Invoke(false);
                return;
            }
            if (sourcePath == null || sourcePath.Count <= 1)
            {
                onFinished?.Invoke(true);
                return;
            }

            // 拷贝一份路径快照，防止后续命令切换清理 TroopSystem.movePath 影响步进。
            List<Cell> path = new List<Cell>(sourcePath);
            int stepIndex = 1;
            bool pendingAmbushStop = false;

            void Finish(bool reachedDest)
            {
                troop.suppressSwornCheerDuringStep = false;
                if (troop.IsAlive)
                    troop.FinalizeStopAt(troop.cell);
                onFinished?.Invoke(reachedDest);
            }

            bool CanStopAt(int index)
            {
                Cell cell = path[index];
                return cell.CanStay(troop) || (allowBuildingFinal && index == path.Count - 1
                    && cell.troop == null && cell.building != null
                    && cell.building.IsCityBase() && cell.building.IsSameForce(troop));
            }

            // 借道前确认前方还有落脚点，避免走到友军身上才发现出口被挡。
            bool HasExit(int index)
            {
                for (int i = index + 1; i < path.Count; i++)
                {
                    if (path[i] == null || !path[i].CanPassThrough(troop, false))
                        return false;
                    if (CanStopAt(i))
                        return true;
                }
                return false;
            }

            void RunNextStep()
            {
                if (!troop.IsAlive)
                {
                    Finish(false);
                    return;
                }

                // 借道时 troop.cell 保留上一个合法站位，动画和视野仍从上一步的实际格出发。
                Cell cur = path[stepIndex - 1];
                Cell next = path[stepIndex];
                bool isFinalPathStep = stepIndex == path.Count - 1;
                if (cur == null || next == null)
                {
                    Finish(false);
                    return;
                }

                // 必须在 UpdateCell 写入占位前判断；写入后 CanStay 连自己也会判为占用。
                bool canStopHere = CanStopAt(stepIndex);
                if (!next.CanPassThrough(troop, false) || (!canStopHere && !HasExit(stepIndex)))
                {
                    PlayerMessage.AddTextMessage($"{troop.ColorName}前方无法通行，已停止移动！", troop.BelongForce, cur.x, cur.y);
                    Finish(false);
                    return;
                }

                // 整段移动期间抑制中间格触发兄弟同心，留到 FinalizeStopAt 统一结算一次。
                troop.suppressSwornCheerDuringStep = true;
                TroopMoveEvent ev = RenderEvent.Instance.Create<TroopMoveEvent>();
                ev.Init(troop, cur, next, canStopHere, () =>
                {
                    if (!troop.IsAlive)
                    {
                        Finish(false);
                        return;
                    }

                    Scenario scenario = Scenario.Cur;
                    Map map = scenario != null ? scenario.Map : null;

                    // 扣减本步真实移动消耗；踩进真实 ZOC 则吃光当前地形剩余移动力。
                    bool hitRealZoc = map != null && map.IsZOC(troop, next, false);
                    if (hitRealZoc)
                    {
                        int fullAbility = System.Math.Max(troop.GetRemainingMoveAbility(false), troop.GetRemainingMoveAbility(true))
                            + troop.moveCostUsedThisTurn;
                        troop.moveCostUsedThisTurn = System.Math.Max(troop.moveCostUsedThisTurn, fullAbility);
                    }
                    else
                    {
                        troop.moveCostUsedThisTurn += troop.MoveCost(next);
                    }

                    bool discovered = FogSystem.Instance != null && FogSystem.Instance.LastStepDiscoveredHiddenEnemy;
                    if (discovered)
                        pendingAmbushStop = true;

                    // 规则：移动后第一次发现隐藏单位后就直接停止，待第二次发起移动。
                    if (pendingAmbushStop && canStopHere)
                    {
                        if (discovered)
                            PlayerMessage.AddTextMessage($"{troop.ColorName}发现隐藏敌情，已停止移动！", troop.BelongForce, next.x, next.y);
                        Finish(false);
                        return;
                    }

                    // 踩入隐藏敌军产生的真实 ZOC，同样立即停步。
                    if (hitRealZoc && !isFinalPathStep && canStopHere)
                    {
                        PlayerMessage.AddTextMessage($"{troop.ColorName}进入敌军控制区域，已停止移动！", troop.BelongForce, next.x, next.y);
                        Finish(false);
                        return;
                    }

                    stepIndex++;
                    if (stepIndex >= path.Count)
                    {
                        Finish(!pendingAmbushStop);
                        return;
                    }

                    // 检查剩余移动力是否还够进入下一格（防止寻路未计入真实 ZOC 时透支）。
                    Cell following = path[stepIndex];
                    if (following != null && map != null)
                    {
                        int remaining = troop.GetRemainingMoveAbility(following.IsWater);
                        if (remaining <= 0 || (remaining < troop.MoveCost(following) && !map.IsZOC(troop, following, false)))
                        {
                            if (canStopHere)
                            {
                                Finish(false);
                                return;
                            }
                        }
                    }

                    RunNextStep();
                });
                RenderEvent.Instance.Add(ev);
            }

            RunNextStep();
        }
    }
}
