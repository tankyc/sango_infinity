/*
 * 文件名：TacticalCoordinator.cs
 * 描述：部队层协同（方案 4.5 / 6.4）——目标预约与溢出伤害抑制。
 *
 * 现状问题：
 *   多支部队各自按单步效用择优，可能同时围殴一个已必死目标（overkill），
 *   也可能无视同一条补给线；缺少跨部队的"谁在打谁"的共享黑板。
 *
 * 本类提供一块每回合黑板：
 *   · 记录本回合已被"预约"的目标及投入次数；
 *   · 在候选评分阶段对重复目标做轻微降权、对被组合技指定的焦点目标豁免；
 *   · 对行动后仍未消灭的目标继续累计，供同 actor 后续部队参考。
 *
 * 【actor 分区】黑板按协作个体分键：玩家 = 委任军团，电脑势力 = 势力。
 * 一个军团 / 势力的目标预约与焦点不会影响另一个 actor 的评分。
 *
 * 所有行为都由 AIConfig.useTargetReservation 控制，关闭时完全回到旧逻辑。
 */

using System.Collections.Generic;
using Sango.Tools;

namespace Sango.Core
{
    /// <summary>部队层协同黑板（单线程前提）。</summary>
    public static class TacticalCoordinator
    {
        // actor 键 → (目标 Id → 本回合已被多少支部队选为攻击目标)
        // actor：玩家 = 军团，电脑势力 = 势力。不同 actor 的预约互不影响。
        static readonly Dictionary<long, Dictionary<int, int>> engagement =
            new Dictionary<long, Dictionary<int, int>>(16);
        // 部队 Id → 本回合登记的目标 Id（部队 Id 全局唯一，无需按 actor 分）
        static readonly Dictionary<int, int> recordedTroopTarget = new Dictionary<int, int>(128);
        // actor 键 → 组合技焦点目标集合：不对其做重复降权
        static readonly Dictionary<long, HashSet<int>> comboFocus =
            new Dictionary<long, HashSet<int>>(16);
        static int turn = -1;

        /// <summary>回合开始：清空黑板。</summary>
        public static void BeginTurn(int currentTurn)
        {
            if (turn == currentTurn)
                return;
            Reset();
            turn = currentTurn;
        }

        /// <summary>
        /// 无条件清空黑板（剧本切换 / 读档时调用；正常回合切换由 <see cref="BeginTurn"/> 处理）。
        /// 会把回合标记一起复位，确保同一回合号在新剧本里也能重新生效。
        /// </summary>
        public static void Reset()
        {
            turn = -1;
            // 保留外层 actor 字典与内层容量，只清内容：避免每回合重建几十个小字典。
            foreach (KeyValuePair<long, Dictionary<int, int>> kv in engagement)
                kv.Value.Clear();
            recordedTroopTarget.Clear();
            foreach (KeyValuePair<long, HashSet<int>> kv in comboFocus)
                kv.Value.Clear();
        }

        /// <summary>登记组合技焦点目标（同一目标允许集中火力）。按 actor 隔离。</summary>
        public static void RegisterComboFocus(int forceId, int corpsId, int targetId)
        {
            if (targetId <= 0)
                return;
            GetFocusSet(CooperationPlanner.ActorKey(forceId, corpsId), true).Add(targetId);
        }

        /// <summary>清理焦点登记（每次战役规划后重建）。</summary>
        public static void ClearComboFocus()
        {
            comboFocus.Clear();
        }

        /// <summary>某目标本回合被预约的次数（所有 actor 合计，供外部观测）。</summary>
        public static int GetEngagement(int targetId)
        {
            if (targetId <= 0)
                return 0;
            int total = 0;
            foreach (KeyValuePair<long, Dictionary<int, int>> kv in engagement)
            {
                int n;
                if (kv.Value.TryGetValue(targetId, out n))
                    total += n;
            }
            return total;
        }

        /// <summary>除指定部队之外，同 actor 本回合有多少支部队预约了该目标。</summary>
        static int GetOtherEngagement(long actor, int troopId, int targetId)
        {
            Dictionary<int, int> map = GetEngagementMap(actor, false);
            if (map == null || map.Count == 0)
                return 0;
            int n;
            if (!map.TryGetValue(targetId, out n) || n <= 0)
                return 0;
            int reservedTarget;
            if (recordedTroopTarget.TryGetValue(troopId, out reservedTarget) && reservedTarget == targetId)
                n--;
            return n;
        }

        static Dictionary<int, int> GetEngagementMap(long actor, bool create)
        {
            Dictionary<int, int> map;
            if (engagement.TryGetValue(actor, out map))
                return map;
            if (!create)
                return null;
            map = new Dictionary<int, int>(16);
            engagement[actor] = map;
            return map;
        }

        static HashSet<int> GetFocusSet(long actor, bool create)
        {
            HashSet<int> set;
            if (comboFocus.TryGetValue(actor, out set))
                return set;
            if (!create)
                return null;
            set = new HashSet<int>();
            comboFocus[actor] = set;
            return set;
        }

        /// <summary>
        /// 候选评分偏置：对"已被预约"的敌方目标降权，避免多支部队堆在同一目标上。
        /// </summary>
        public static void ScaleCandidateWeights(Troop self, WeightList<TroopAIUtility.PriorityActionData> list)
        {
            if (self == null || list == null || list.Count == 0)
                return;
            AIConfig cfg = AIConfig.Instance;
            if (cfg == null)
                return;

            long actor = CooperationPlanner.ActorKeyOf(self);
            Dictionary<int, int> actorEngagement = GetEngagementMap(actor, false);

            // 【区域控制】纯移动候选若落入高威胁格，轻度降权，减少"逛街进枪口"。
            // 只在有敌方威胁时触发；进攻候选（targets 非空）不受影响，避免压制正常交战。
            float penalty = cfg.tacticalRepeatTargetPenalty;
            // 后面是否还会执行一次预约降权；会的话把排序推迟到最后统一做一次。
            bool hasReservationPass = cfg.useTargetReservation
                && penalty < 1f
                && actorEngagement != null
                && actorEngagement.Count > 0;

            if (cfg.useThreatMap && cfg.tacticalThreatPenalty < 1f)
            {
                float threatPenalty = cfg.tacticalThreatPenalty;
                float threshold = cfg.threatAvoidThreshold;
                list.ScaleWeights(data =>
                {
                    if (data.targets != null && data.targets.Length > 0)
                        return false;
                    if (data.movetoCell == null)
                        return false;
                    return AIThreatMap.RelativeThreat(self.BelongForce, data.movetoCell) >= threshold;
                }, threatPenalty, !hasReservationPass);
            }

            if (!hasReservationPass)
                return;

            HashSet<int> focus = GetFocusSet(actor, false);
            list.ScaleWeights(data =>
            {
                Troop target = GetPrimaryEnemyTarget(self, data);
                if (target == null)
                    return false;
                if (focus != null && focus.Contains(target.Id))
                    return false;
                // 组合技计划保护的目标（火球 / 连锁火 / 点火范围内的敌军）不降权，
                // 否则第二个点火者会被自己的协同机制压掉。
                if (ComboPlanner.IsProtectedTarget(self, target))
                    return false;
                // 排除本部队自己那一次登记：否则同一部队重复评估同一目标时会被自己降权。
                return GetOtherEngagement(actor, self.Id, target.Id) > 0;
            }, penalty);
        }

        /// <summary>记录本次选择，供同势力后续部队参考。</summary>
        public static void RecordChoice(Troop self, TroopAIUtility.PriorityActionData data)
        {
            if (self == null || data == null)
                return;
            AIConfig cfg = AIConfig.Instance;
            if (cfg == null || !cfg.useTargetReservation)
                return;

            int targetId = GetPrimaryEnemyTargetId(self, data);
            if (targetId <= 0)
                return;
            // 同一支部队在一回合内可能被多次评分（搜索移动 / 换目标），只登记第一次
            int reservedTarget;
            if (recordedTroopTarget.TryGetValue(self.Id, out reservedTarget))
                return;
            recordedTroopTarget[self.Id] = targetId;
            long actor = CooperationPlanner.ActorKeyOf(self);
            Dictionary<int, int> map = GetEngagementMap(actor, true);
            int n;
            map[targetId] = map.TryGetValue(targetId, out n) ? n + 1 : 1;
        }

        /// <summary>从候选动作里取第一个敌方部队目标（没有则返回 null）。</summary>
        static Troop GetPrimaryEnemyTarget(Troop self, TroopAIUtility.PriorityActionData data)
        {
            SangoObject[] targets = data.targets;
            if (targets == null)
                return null;
            for (int i = 0; i < targets.Length; i++)
            {
                Troop target = targets[i] as Troop;
                if (target == null || !target.IsAlive)
                    continue;
                if (target.BelongForce == self.BelongForce)
                    continue;
                return target;
            }
            return null;
        }

        /// <summary>从候选动作里取第一个敌方部队目标 Id（没有则返回 0）。</summary>
        static int GetPrimaryEnemyTargetId(Troop self, TroopAIUtility.PriorityActionData data)
        {
            Troop target = GetPrimaryEnemyTarget(self, data);
            return target != null ? target.Id : 0;
        }
    }
}
