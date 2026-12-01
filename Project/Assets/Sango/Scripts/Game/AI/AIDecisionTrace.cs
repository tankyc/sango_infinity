/*
 * 文件名：AIDecisionTrace.cs
 * 描述：AI 决策追踪（方案 5.2 可解释 / 11.7 AIDecisionTrace）。
 *
 * 目标：出问题时能直接回答三个问题 ——
 *   1. 这支部队当时有几个候选？
 *   2. 被选中的是哪一步（技能 / 落点 / 目标数）？
 *   3. 它的权重与全场最高权重差多少？
 *
 * 实现：固定容量环形缓冲，关闭时只多一次静态属性读取；
 *       开启时每条决策写入一个 32 字节的轻量结构，不做字符串拼接、不分配。
 */

using Sango.Tools;

namespace Sango.Core
{
    /// <summary>一条决策追踪记录。</summary>
    public struct AIDecisionTraceEntry
    {
        public int Turn;
        public int TroopId;
        public int SkillId;
        public int ChosenWeight;
        public int TopWeight;
        public int CandidateCount;
        public int TargetCount;
        /// <summary>1 = 命中组合技偏置，2 = 命中目标预约降权。</summary>
        public int Flags;
    }

    /// <summary>决策追踪环形缓冲（单线程前提）。</summary>
    public static class AIDecisionTrace
    {
        const int Capacity = 2048;
        static readonly AIDecisionTraceEntry[] entries = new AIDecisionTraceEntry[Capacity];
        static int head;
        static int count;

        public static bool Enabled
        {
            get { return AIConfig.Instance != null && AIConfig.Instance.aiTraceEnabled; }
        }

        /// <summary>记录一条决策。</summary>
        public static void Record(Troop troop, TroopAIUtility.PriorityActionData data,
            WeightList<TroopAIUtility.PriorityActionData> list, int flags)
        {
            if (!Enabled || troop == null || data == null)
                return;

            int chosen;
            if (!list.TryGetWeight(data, out chosen))
                chosen = 0;

            AIDecisionTraceEntry entry;
            entry.Turn = Scenario.Cur != null ? Scenario.Cur.TurnCount : 0;
            entry.TroopId = troop.Id;
            entry.SkillId = data.skill != null ? data.skill.Id : 0;
            entry.ChosenWeight = chosen;
            entry.TopWeight = list.MaxWeight();
            entry.CandidateCount = list.Count;
            entry.TargetCount = data.targets != null ? data.targets.Length : 0;
            entry.Flags = flags;

            entries[head] = entry;
            head = (head + 1) % Capacity;
            if (count < Capacity)
                count++;
        }

        /// <summary>最近 <paramref name="index"/> 条（0 = 最新）。</summary>
        public static bool TryGetRecent(int index, out AIDecisionTraceEntry entry)
        {
            entry = default;
            if (index < 0 || index >= count)
                return false;
            int i = head - 1 - index;
            if (i < 0)
                i += Capacity;
            entry = entries[i];
            return true;
        }

        /// <summary>输出最近若干条决策（用于调试面板 / 日志）。</summary>
        public static void DumpRecent(int n)
        {
            if (!Enabled)
                return;
            if (n > count)
                n = count;
            for (int i = 0; i < n; i++)
            {
                AIDecisionTraceEntry e;
                if (!TryGetRecent(i, out e))
                    break;
                Sango.Log.Info($"[AI追踪] 回合{e.Turn} 部队{e.TroopId} 技能{e.SkillId} " +
                               $"权重{e.ChosenWeight}/{e.TopWeight} 候选{e.CandidateCount} 目标{e.TargetCount} 标记{e.Flags}");
            }
        }

        public static void Clear()
        {
            head = 0;
            count = 0;
        }
    }
}
