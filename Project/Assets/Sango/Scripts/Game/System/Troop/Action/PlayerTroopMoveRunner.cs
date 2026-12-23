/*
 * 文件名：PlayerTroopMoveRunner.cs
 * 描述：玩家部队命令的移动阶段。可见路线整段排队，进入迷雾时逐格执行。
 * 注意：仅用于玩家手动操作部队，AI 部队移动逻辑保持不变。
 */

using System;
using System.Collections.Generic;
using Sango.Render;

namespace Sango.Core.Player
{
    /// <summary>
    /// 玩家部队命令共用的移动流程。
    /// </summary>
    public static class PlayerTroopMoveRunner
    {
        /// <summary>
        /// 按下令时的视野选择移动方式，途中视野变化不切换流程。
        /// </summary>
        /// <param name="troop">玩家部队</param>
        /// <param name="sourcePath">寻路得到的格序列（含起点与终点）</param>
        /// <param name="onFinished">
        /// 抵达终点返回 true；受阻、移动力不足或阵亡返回 false。
        /// </param>
        /// <param name="allowBuildingFinal">终点是否允许停驻在建筑格上（仅己方城池入城为 true）</param>
        public static void StartMove(Troop troop, List<Cell> sourcePath, Action<bool> onFinished, bool allowBuildingFinal = false)
        {
            if (troop == null || !troop.IsAlive || troop.cell == null || sourcePath == null
                || sourcePath.Count == 0 || sourcePath[0] != troop.cell)
            {
                onFinished?.Invoke(false);
                return;
            }
            if (sourcePath.Count == 1)
            {
                onFinished?.Invoke(true);
                return;
            }

            // 即使终点可见，穿过两片视野之间的迷雾也可能遇到隐藏阻挡。
            bool fogActive = FogIntel.IsActive;
            for (int i = 1; i < sourcePath.Count; i++)
            {
                Cell cell = sourcePath[i];
                if (cell == null)
                {
                    onFinished?.Invoke(false);
                    return;
                }
                if (fogActive && FogIntel.GetCellVisibility(cell.x, cell.y) < FogVisibility.Visible)
                {
                    StartFogMove(troop, sourcePath, onFinished, allowBuildingFinal);
                    return;
                }
            }

            // 普通命令沿用原流程：一次排好整条路径，仅末格更新占位、结算停驻并回调。
            Cell end = sourcePath[sourcePath.Count - 1];
            if (!CanStopAt(troop, end, allowBuildingFinal))
            {
                onFinished?.Invoke(false);
                return;
            }

            bool cancelled = false;
            void Interrupt()
            {
                if (cancelled) return;
                cancelled = true;
                onFinished?.Invoke(false);
            }

            Cell start = troop.cell;
            for (int i = 1; i < sourcePath.Count; i++)
            {
                Cell dest = sourcePath[i];
                bool last = i == sourcePath.Count - 1;
                var move = RenderEvent.Instance.Create<TroopMoveEvent>();
                move.Init(troop, start, dest, last, last ? () => onFinished?.Invoke(troop.IsAlive) : null);
                move.onInterrupted = Interrupt;
                move.isCancelled = () => cancelled;
                RenderEvent.Instance.Add(move);
                start = dest;
            }
        }

        static bool CanStopAt(Troop troop, Cell cell, bool allowBuilding)
        {
            return cell != null && (cell.CanStay(troop) || (allowBuilding && cell.troop == null
                && cell.building != null && cell.building.IsCityBase() && cell.building.IsSameForce(troop)));
        }

        static void StartFogMove(Troop troop, List<Cell> sourcePath, Action<bool> onFinished, bool allowBuildingFinal)
        {
            // 拷贝一份路径快照，防止后续命令切换清理 TroopSystem.movePath 影响步进。
            List<Cell> path = new List<Cell>(sourcePath);
            int stepIndex = 1;

            bool finished = false;
            void Finish(bool reachedDest)
            {
                if (finished) return;
                finished = true;
                troop.suppressSwornCheerDuringStep = false;
                bool finalized = false;
                try
                {
                    if (troop.IsAlive && stepIndex > 1)
                        troop.FinalizeStopAt(troop.cell);
                    finalized = true;
                }
                finally { onFinished?.Invoke(finalized && reachedDest && troop.IsAlive); }
            }

            // 通常只检查下一格。遇到只能借道的友军或建筑时，先确认能走到下一个合法站位。
            // 预查不扣费，每次动画完成后只结算实际走过的一格。
            bool TryPlanStep(out bool canStopHere, out int stepCost)
            {
                canStopHere = false;
                stepCost = 0;
                int transitCost = 0;
                Map map = Scenario.Cur?.Map;
                for (int i = stepIndex; i < path.Count; i++)
                {
                    Cell cell = path[i];
                    if (cell == null || !cell.moveAble || !cell.CanMove(troop) || !cell.CanPassThrough(troop, false))
                        return false;

                    int remaining = troop.GetRemainingMoveAbility(cell.IsWater) - transitCost;
                    if (remaining <= 0)
                        return false;

                    // 与地图移动范围一致，进入实际敌军控制区会用完剩余移动力，不能借道穿过。
                    bool zoc = map != null && map.IsZOC(troop, cell, false);
                    int cost = zoc ? remaining : troop.MoveCost(cell);
                    if (cost > remaining)
                        return false;

                    bool canStop = CanStopAt(troop, cell, allowBuildingFinal && i == path.Count - 1);
                    if (i == stepIndex)
                    {
                        canStopHere = canStop;
                        // 水陆共用已消耗值，进入控制区后换地形也不能再走。
                        stepCost = zoc ? Math.Max(remaining, troop.GetRemainingMoveAbility(!cell.IsWater)) : cost;
                    }
                    if (canStop)
                        return true;
                    if (zoc)
                        return false;
                    transitCost += cost;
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
                if (cur == null || !TryPlanStep(out bool canStopHere, out int stepCost))
                {
                    if (cur != null)
                        PlayerMessage.AddTextMessage($"{troop.ColorName}无法继续前进，已停止移动！", troop.BelongForce, cur.x, cur.y);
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

                    troop.moveCostUsedThisTurn += stepCost;
                    stepIndex++;
                    if (stepIndex == path.Count)
                        Finish(true);
                    else
                        RunNextStep();
                });
                ev.onInterrupted = () => Finish(false);
                RenderEvent.Instance.Add(ev);
            }

            RunNextStep();
        }
    }
}
