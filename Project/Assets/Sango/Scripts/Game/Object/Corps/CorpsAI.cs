using System;
using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>
    /// 军团 AI 命令集合。
    /// <para>
    /// partial 拆分：CorpsAIDistrict.cs 承载"行动力分配 + 据点轮转调度"
    /// </para>
    /// </summary>
    public partial class CorpsAI
    {
        public static bool AICities(Corps corps, Scenario scenario)
        {
            for (int i = 0; i < scenario.citySet.Count; ++i)
            {
                var c = scenario.citySet[i];
                if (c != null && c.IsAlive && c.BelongForce == corps.BelongForce && c.BelongCorps == corps && !c.ActionOver)
                {
                    if (!c.DoAI(scenario))
                        return false;
                    if (c.ActionOver && i + 1 < scenario.citySet.Count && AIDecisionScheduler.ShouldYield())
                        return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 例如"正在移动的补给队"应当先于"原地待命的部队"行动，否则后者可能先占掉格子。
        /// <para>
        /// 第一级已对齐：<see cref="Troop.requestForceId"/> &gt;= 0 的援军部队优先行动。
        /// </para>
        /// </summary>
        /// <param name="corps">军团</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>全部部队执行完毕返回 true</returns>
        public static bool AITroops(Corps corps, Scenario scenario)
        {
            //    并为攻城器械预约通道 / 给占位友军下让路命令。
            using (AIDiagnostics.Measure(AIDiagPhase.FieldTempo))
            {
                FieldTempoPlanner.PrepareCorps(corps, scenario);
            }

            // ① 收集本军团未行动的部队
            List<Troop> unitList = new List<Troop>();
            for (int i = 0; i < scenario.troopsSet.Count; ++i)
            {
                var c = scenario.troopsSet[i];
                if (c != null && c.IsAlive && c.BelongForce == corps.BelongForce
                    && c.BelongCorps == corps && !c.ActionOver)
                {
                    unitList.Add(c);
                }
            }

            // ② 排序
            unitList.Sort((a, b) =>
            {
                // 【新出兵优先】刚组建、还停在城头的部队排最前，先把它送出城再驱动别的部队。
                // 原因：本项目出兵是异步渲染，同一据点本轮派出的部队在落地前都占着城池中心格，
                // 不先清空就会互相覆盖 cell.troop（重叠）
                if (a.isNewEmitted != b.isNewEmitted)
                    return a.isNewEmitted ? -1 : 1;

                // 战场节奏票据：撤退 > 让路 > 控制 > 器械 > 突击 > 器械/护卫 > 运输。
                // 放在 isNewEmitted 之后、requestForceId 之前：
                //   新出兵必须最先清空城头；援军请求是外部契约，优先级低于本回合的保命动作。
                int at = FieldTempoPlanner.GetSortPriority(a);
                int bt = FieldTempoPlanner.GetSortPriority(b);
                if (at != bt)
                    return bt.CompareTo(at);

                // 第一级：援军部队优先
                bool aRequest = a.requestForceId >= 0;
                bool bRequest = b.requestForceId >= 0;
                if (aRequest != bRequest)
                    return aRequest ? -1 : 1;

                // 指令优先级降序
                int ap = GetUnitOrderPriority(a.missionType);
                int bp = GetUnitOrderPriority(b.missionType);
                if (ap != bp)
                    return bp.CompareTo(ap);
                // 携带金降序
                if (a.gold != b.gold)
                    return b.gold.CompareTo(a.gold);
                // Id 升序
                return a.Id.CompareTo(b.Id);
            });

            // ③ 逐支执行
            for (int i = 0; i < unitList.Count; ++i)
            {
                Troop troop = unitList[i];

                // 【出城串行】同一据点的多支新兵不能并行出城：
                // 它们都还站在同一个城格上，而 FindLeaveBuildingCell 选落脚点时
                // 移动中的部队尚未写入目标格的 troop 引用（CanStay 拦不住），
                // 两支部队会选中同一格 → 落地后互相覆盖，表现为部队重叠。
                // 这里只放行队首，其余继续排队；前一支落地时 Troop.UpdateCell
                // 会把它移出 pendingOutTroops，队首自然顺延到下一条。
                if (troop.isNewEmitted)
                {
                    City home = troop.BelongCity;
                    if (home != null && home.pendingOutTroop != null && home.pendingOutTroop != troop)
                        continue;
                }

                if (!troop.DoAI(scenario))
                    return false;
                // 跳过排队中的部队不算已经推进，至少让一支部队完成行动再让出。
                if (troop.ActionOver && i + 1 < unitList.Count && AIDecisionScheduler.ShouldYield())
                    return false;
            }
            return true;
        }

        /// <summary>
        /// 部队指令优先级。
        ///
        /// 本项目按**任务性质**映射到同名档位（不按枚举值，枚举值只是存储顺序）。
        /// </summary>
        /// <param name="missionType">部队任务类型</param>
        /// <returns>优先级（越大越先行动）</returns>
        static int GetUnitOrderPriority(int missionType)
        {
            switch ((MissionType)missionType)
            {
                // 待机 / 攻城
                case MissionType.None:
                case MissionType.TroopStay:
                    return -1;

                // 移动 / 撤退 / 补给 —— 5
                case MissionType.TroopMovetoCity:
                case MissionType.TroopMovetoCell:
                case MissionType.TroopMovetoBuild:
                case MissionType.TroopReturnCity:
                case MissionType.TroopTransformGoodsToCity:
                case MissionType.TroopSupplyTroop:
                case MissionType.TroopAskSupply:
                    return 5;

                // 攻击 / 征服 —— 3
                case MissionType.TroopDestroyTroop:
                case MissionType.TroopHarassCity:
                case MissionType.TroopBanishTroop:
                case MissionType.TroopOccupyCity:
                case MissionType.TroopDestroyBuilding:
                    return 3;

                // 安装 / 修复 —— 2
                case MissionType.TroopBuildBuilding:
                case MissionType.TroopFixBuilding:
                    return 2;

                // 护卫 —— 1
                case MissionType.TroopProtectBuilding:
                case MissionType.TroopProtectTroop:
                case MissionType.TroopProtectCity:
                    return 1;

                default:
                    return -1;
            }
        }

    }
}
