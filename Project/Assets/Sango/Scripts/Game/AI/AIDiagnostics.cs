/*
 * 文件名：AIDiagnostics.cs
 * 描述：AI 诊断与性能计时。
 *
 * 设计目标：
 *   1. 零成本关闭：AIConfig.aiDiagnostics 为 false 时，所有 Measure 调用只返回默认结构体，
 *      不取时间戳、不写数组，热路径几乎无开销（一次静态属性读取）。
 *   2. 分层计时：按 AI 决策栈的每一层分别累计"总耗时 / 调用次数 / 单次峰值"，
 *      便于直接定位是势力层、军团层、据点层还是部队层吃掉了帧预算。
 *   3. 回合摘要：按 Scenario.Run 每次返回登记一帧 AI 推进耗时（含 mid-turn 让出帧），
 *      每 N 回合输出一次帧数与峰值 / p99，可直接对照方案 2.2 的性能指标。
 *
 * 使用方式：
 *   using (AIDiagnostics.Measure(AIDiagPhase.TroopAI)) { ... }
 *
 * 说明：Stopwatch.GetTimestamp() 在 Windows 上为 QPC，纳秒级分辨率、无分配，
 *       因此在开启诊断时也不会产生 GC 压力。
 */

using System;
using System.Diagnostics;
using System.Text;

namespace Sango.Core
{
    /// <summary>AI 决策栈的计时阶段。</summary>
    public enum AIDiagPhase
    {
        /// <summary>Scenario.Run 整帧（含渲染事件阻塞）。</summary>
        ScenarioRun = 0,
        /// <summary>Force.DoAI 单个势力。</summary>
        ForceAI = 1,
        /// <summary>CorpsAIDistrict.AIDistrictCommand 军团调度。</summary>
        CorpsDistrict = 2,
        /// <summary>CityAI.DoOutpostAI 据点调度。</summary>
        OutpostAI = 3,
        /// <summary>Troop.DoAI 单支部队。</summary>
        TroopAI = 4,
        /// <summary>TroopAIUtility.PriorityAction 战术候选评分。</summary>
        PriorityAction = 5,
        /// <summary>战役层 FrontPlanner 规划。</summary>
        FrontPlan = 6,
        /// <summary>人才调度 PersonnelPlanner。</summary>
        PersonnelPlan = 7,
        /// <summary>物资调度 LogisticsPlanner。</summary>
        LogisticsPlan = 8,
        /// <summary>组合技编排 ComboPlanner。</summary>
        ComboPlan = 9,
        /// <summary>世界快照重建。</summary>
        Snapshot = 10,
        /// <summary>协作层 CooperationPlanner 规划。</summary>
        CooperationPlan = 11,
        /// <summary>战场节奏 FieldTempoPlanner 准备。</summary>
        FieldTempo = 12,
        /// <summary>位移战法 DisplacementPlanner 预测。</summary>
        Displacement = 13,
        /// <summary>计策层 StratagemSelector 评估。</summary>
        Stratagem = 14,
        /// <summary>部队行动前准备（PrepareByAIType / UpdateAIOrder 目标决策）。</summary>
        TroopPrepareAI = 15,
        /// <summary>部队任务行为 Prepare 的目标扫描。</summary>
        TroopMissionPrepare = 16,
        /// <summary>部队任务行为 DoAI 执行（移动 / 攻击 / 技能）。</summary>
        TroopMissionRun = 17,
        /// <summary>Map.GetDirectPath 全量 BFS。</summary>
        PathDirect = 18,
        /// <summary>Map.GetMinCostDirectPath 代价寻路。</summary>
        PathMinCost = 19,
        /// <summary>Map.GetMovePath 移动路径（BFS + 移动范围过滤）。</summary>
        PathMove = 20,
        /// <summary>Map.GetMoveRange 移动范围展开。</summary>
        PathMoveRange = 21,
        /// <summary>PriorityAction 候选枚举（技能 × 落点 × 施法格）。</summary>
        PriorityScan = 22,
        /// <summary>PriorityAction 候选评分与入池。</summary>
        PriorityScore = 23,
        /// <summary>PriorityAction 协同 / 战术 / 计策偏置。</summary>
        PriorityBias = 24,
        Observation = 25,
        FoldLearning = 26,
        FormationRank = 27,
        Deployment = 28,
        Intent = 29,
        ScenarioActiveFrame = 30,
        Count = 31
    }

    /// <summary>
    /// 计时作用域。关闭诊断时 <see cref="active"/> 为 false，Dispose 直接返回。
    /// </summary>
    public readonly struct AIDiagScope : IDisposable
    {
        readonly long start;
        readonly AIDiagPhase phase;
        readonly bool active;

        internal AIDiagScope(AIDiagPhase phase)
        {
            this.phase = phase;
            this.start = Stopwatch.GetTimestamp();
            this.active = true;
        }

        public void Dispose()
        {
            if (!active)
                return;
            long elapsed = Stopwatch.GetTimestamp() - start;
            AIDiagnostics.Record(phase, elapsed);
            // Scenario.Run 的计时作用域等价于"一次 AI 帧推进"（含 mid-turn 让出帧），
            // 在这里登记帧采样，关闭诊断时不会进入本方法。
            if (phase == AIDiagPhase.ScenarioRun)
                AIDiagnostics.RecordFrame(elapsed);
        }
    }

    /// <summary>AI 诊断中心（单线程前提，与现有 AI 一致）。</summary>
    public static class AIDiagnostics
    {
        const int PhaseCount = (int)AIDiagPhase.Count;

        static readonly long[] totalTicks = new long[PhaseCount];
        static readonly long[] maxTicks = new long[PhaseCount];
        static readonly long[] callCounts = new long[PhaseCount];

        // 整轮累计：不受 Dump/ResetAccumulators 的按回合摘要复位影响，
        // 用于回归报告给出"整轮真实峰值"。仅在新剧本 / 测试开始时清零。
        static readonly long[] lifeTotalTicks = new long[PhaseCount];
        static readonly long[] lifeMaxTicks = new long[PhaseCount];
        static readonly long[] lifeCallCounts = new long[PhaseCount];
        const int HistogramEnd = 2048;
        static readonly int[,] histogram = new int[PhaseCount, HistogramEnd + 1];

        // 10 microseconds per bin. For overflow return a conservative upper bound and report its count.
        public static double Percentile(AIDiagPhase phase, int percentile)
        {
            int p = (int)phase;
            long wanted = (lifeCallCounts[p] * percentile + 99) / 100;
            if (wanted <= 0) return 0;
            for (int i = 0; i < HistogramEnd; i++)
                if ((wanted -= histogram[p, i]) <= 0) return i / 100.0;
            return GetLifetimeMaxMs(phase);
        }

        public static int Overflow(AIDiagPhase phase) => histogram[(int)phase, HistogramEnd];

        // 帧级采样：每次 Scenario.Run 返回（含 mid-turn 让出帧）记录一帧 AI 推进耗时。
        const int FrameSampleCapacity = 256;
        static readonly long[] frameSamples = new long[FrameSampleCapacity];
        static int frameSampleCount;
        static int frameSampleCursor;

        static long turnFrameTicks;
        static long turnFrameMaxTicks;
        static long turnFrameCount;
        static bool turnActive;
        static int lastDumpTurn = int.MinValue;

        static readonly StringBuilder Sb = new StringBuilder(512);

        /// <summary>是否启用诊断（读配置，热路径每次只多一次静态属性访问）。</summary>
        public static bool Enabled
        {
            get { return AIConfig.Instance != null && AIConfig.Instance.aiDiagnostics; }
        }

        /// <summary>取得一个计时作用域；未启用时返回不生效的默认值。</summary>
        public static AIDiagScope Measure(AIDiagPhase phase)
        {
            if (!Enabled)
                return default;
            return new AIDiagScope(phase);
        }

        /// <summary>记录一次耗时（由 <see cref="AIDiagScope"/> 调用）。</summary>
        public static void Record(AIDiagPhase phase, long ticks)
        {
            int i = (int)phase;
            totalTicks[i] += ticks;
            callCounts[i]++;
            if (ticks > maxTicks[i])
                maxTicks[i] = ticks;

            lifeTotalTicks[i] += ticks;
            lifeCallCounts[i]++;
            long bin = (ticks * 100000L + Stopwatch.Frequency - 1) / Stopwatch.Frequency;
            histogram[i, (int)Math.Min(HistogramEnd, bin)]++;
            if (ticks > lifeMaxTicks[i])
                lifeMaxTicks[i] = ticks;
        }

        /// <summary>记录一帧耗时（由 Scenario.Run 的计时作用域调用）。</summary>
        static int activeFrameId = -1;
        static long activeFrameTicks;

        public static void FlushActiveFrame()
        {
            if (activeFrameId >= 0) Record(AIDiagPhase.ScenarioActiveFrame,activeFrameTicks);
            activeFrameId = -1;
            activeFrameTicks = 0;
        }

        internal static void RecordFrame(long ticks)
        {
            int frame = UnityEngine.Time.frameCount;
            if (activeFrameId != frame) FlushActiveFrame();
            activeFrameId = frame;
            activeFrameTicks += ticks;
            // 只统计回合进行中的帧：事件演出 / 暂停 / 尚未 TurnStart 的提前返回不是 AI 帧。
            if (!turnActive)
                return;
            turnFrameTicks += ticks;
            if (ticks > turnFrameMaxTicks)
                turnFrameMaxTicks = ticks;
            turnFrameCount++;

            frameSamples[frameSampleCursor] = ticks;
            frameSampleCursor = (frameSampleCursor + 1) % FrameSampleCapacity;
            if (frameSampleCount < FrameSampleCapacity)
                frameSampleCount++;
        }

        /// <summary>回合开始：清空并按回合重启帧统计。</summary>
        public static void BeginTurn(Scenario scenario)
        {
            if (!Enabled)
                return;
            turnActive = true;
            turnFrameTicks = 0;
            turnFrameMaxTicks = 0;
            turnFrameCount = 0;
            frameSampleCount = 0;
            frameSampleCursor = 0;
        }

        /// <summary>
        /// 回合结束：按配置的间隔输出本回合的帧耗时摘要。
        /// 返回是否真的输出了摘要。
        /// </summary>
        public static bool EndTurn(Scenario scenario)
        {
            if (!Enabled || scenario == null || !turnActive)
                return false;
            turnActive = false;

            int interval = AIConfig.Instance.aiDiagLogIntervalTurns;
            if (interval <= 0)
                return false;
            int turn = scenario.TurnCount;
            if (lastDumpTurn != int.MinValue && turn - lastDumpTurn < interval)
                return false;
            lastDumpTurn = turn;
            Dump(scenario);
            return true;
        }

        /// <summary>输出并清空当前累计统计。</summary>
        public static void Dump(Scenario scenario)
        {
            if (!Enabled)
                return;

            double freq = Stopwatch.Frequency;
            Sb.Length = 0;
            Sb.Append("[AI诊断] 第").Append(scenario != null ? scenario.TurnCount : 0).Append("回合 分层耗时(ms):");
            AppendPhase(AIDiagPhase.ScenarioRun, freq);
            AppendPhase(AIDiagPhase.ForceAI, freq);
            AppendPhase(AIDiagPhase.CorpsDistrict, freq);
            AppendPhase(AIDiagPhase.OutpostAI, freq);
            AppendPhase(AIDiagPhase.TroopAI, freq);
            AppendPhase(AIDiagPhase.PriorityAction, freq);
            AppendPhase(AIDiagPhase.FrontPlan, freq);
            AppendPhase(AIDiagPhase.PersonnelPlan, freq);
            AppendPhase(AIDiagPhase.LogisticsPlan, freq);
            AppendPhase(AIDiagPhase.ComboPlan, freq);
            AppendPhase(AIDiagPhase.CooperationPlan, freq);
            AppendPhase(AIDiagPhase.FieldTempo, freq);
            AppendPhase(AIDiagPhase.Displacement, freq);
            AppendPhase(AIDiagPhase.Stratagem, freq);
            AppendPhase(AIDiagPhase.PriorityScan, freq);
            AppendPhase(AIDiagPhase.PriorityScore, freq);
            AppendPhase(AIDiagPhase.PriorityBias, freq);
            AppendPhase(AIDiagPhase.Snapshot, freq);
            Sango.Log.Info(Sb.ToString());

            // 本回合帧耗时摘要（与上面的帧采样口径一致）
            Sb.Length = 0;
            Sb.Append("[AI诊断] 第").Append(scenario != null ? scenario.TurnCount : 0)
              .Append("回合 帧耗时: 帧数=").Append(turnFrameCount)
              .Append(" 累计=").Append(ToMs(turnFrameTicks, freq).ToString("F2"))
              .Append("ms 峰值=").Append(ToMs(turnFrameMaxTicks, freq).ToString("F2")).Append("ms");
            long p99 = GetFrameP99Ticks();
            if (p99 > 0)
                Sb.Append(" p99≈").Append(ToMs(p99, freq).ToString("F2")).Append("ms");
            Sango.Log.Info(Sb.ToString());

            ResetAccumulators();
        }

        /// <summary>把累计统计归零（不关闭开关）。</summary>
        public static void ResetAccumulators()
        {
            for (int i = 0; i < PhaseCount; i++)
            {
                totalTicks[i] = 0;
                maxTicks[i] = 0;
                callCounts[i] = 0;
            }
            frameSampleCount = 0;
            frameSampleCursor = 0;
            turnFrameTicks = 0;
            turnFrameMaxTicks = 0;
            turnFrameCount = 0;
        }

        /// <summary>
        /// 剧本切换 / 读档时复位：清掉摘要间隔与全部累计值。
        /// 新剧本的回合号可能小于旧剧本的 lastDumpTurn，不复位会导致长期不出摘要。
        /// </summary>
        public static void ResetForScenario()
        {
            lastDumpTurn = int.MinValue;
            turnActive = false;
            ResetAccumulators();
            ResetLifetime();
        }

        /// <summary>清空整轮累计（不关闭开关）。</summary>
        public static void ResetLifetime()
        {
            activeFrameId = -1;
            activeFrameTicks = 0;
            Array.Clear(histogram, 0, histogram.Length);
            for (int i = 0; i < PhaseCount; i++)
            {
                lifeTotalTicks[i] = 0;
                lifeMaxTicks[i] = 0;
                lifeCallCounts[i] = 0;
            }
        }

        /// <summary>取得某阶段的平均耗时（毫秒），用于自检与回归。</summary>
        public static double GetAverageMs(AIDiagPhase phase)
        {
            int i = (int)phase;
            if (callCounts[i] == 0)
                return 0;
            return ToMs(totalTicks[i], Stopwatch.Frequency) / callCounts[i];
        }

        /// <summary>取得某阶段的单次峰值（毫秒）。</summary>
        public static double GetMaxMs(AIDiagPhase phase)
        {
            return ToMs(maxTicks[(int)phase], Stopwatch.Frequency);
        }

        /// <summary>取得某阶段的累计调用次数（性能报告用）。</summary>
        public static long GetCallCount(AIDiagPhase phase)
        {
            return callCounts[(int)phase];
        }

        /// <summary>取得某阶段整轮平均耗时（毫秒，不受分回合摘要复位影响）。</summary>
        public static double GetLifetimeAverageMs(AIDiagPhase phase)
        {
            int i = (int)phase;
            if (lifeCallCounts[i] == 0)
                return 0;
            return ToMs(lifeTotalTicks[i], Stopwatch.Frequency) / lifeCallCounts[i];
        }

        /// <summary>取得某阶段整轮单次峰值（毫秒，不受分回合摘要复位影响）。</summary>
        public static double GetLifetimeMaxMs(AIDiagPhase phase)
        {
            return ToMs(lifeMaxTicks[(int)phase], Stopwatch.Frequency);
        }

        /// <summary>取得某阶段整轮调用次数。</summary>
        public static long GetLifetimeCallCount(AIDiagPhase phase)
        {
            return lifeCallCounts[(int)phase];
        }

        static void AppendPhase(AIDiagPhase phase, double freq)
        {
            int i = (int)phase;
            long calls = callCounts[i];
            if (calls == 0)
                return;
            Sb.Append(' ').Append(phase).Append('=')
              .Append(ToMs(totalTicks[i], freq).ToString("F2"))
              .Append("ms/").Append(calls)
              .Append("次(峰值").Append(ToMs(maxTicks[i], freq).ToString("F2")).Append(')');
        }

        static double ToMs(long ticks, double freq)
        {
            return ticks * 1000.0 / freq;
        }

        static long GetFrameP99Ticks()
        {
            int n = frameSampleCount;
            if (n == 0)
                return 0;
            // 复制后插入排序：n ≤ 256，且仅在输出摘要时执行一次，可接受。
            long[] temp = new long[n];
            Array.Copy(frameSamples, temp, n);
            Array.Sort(temp);
            int idx = (int)(n * 0.99);
            if (idx >= n)
                idx = n - 1;
            return temp[idx];
        }
    }

    /// <summary>
    /// 部队任务 Prepare 慢调用日志：用于定位 AI 帧尖峰属于哪种任务、哪个目标。
    /// 只在超过阈值时输出，最多 <see cref="MaxLogs"/> 条，避免刷屏。
    /// </summary>
    public static class TroopAIProfiler
    {
        /// <summary>超过该耗时（ms）才记录。</summary>
        public const double SlowPrepareMs = 3.0;
        /// <summary>任务执行超过该耗时（ms）才记录。</summary>
        public const double SlowRunMs = 3.0;
        /// <summary>单次运行最多记录多少条。</summary>
        public const int MaxLogs = 40;

        static int prepareLogs;
        static int runLogs;

        /// <summary>重置日志配额（测试开始时调用）。</summary>
        public static void ResetStats()
        {
            prepareLogs = 0;
            runLogs = 0;
        }

        public static void ReportPrepare(Troop troop, TroopMissionBehaviour behaviour, long ticks)
        {
            if (prepareLogs >= MaxLogs)
                return;
            double ms = ticks * 1000.0 / Stopwatch.Frequency;
            if (ms < SlowPrepareMs)
                return;
            prepareLogs++;
            Log("AI慢准备", ms, troop, behaviour);
        }

        public static void ReportRun(Troop troop, TroopMissionBehaviour behaviour, long ticks)
        {
            if (runLogs >= MaxLogs)
                return;
            double ms = ticks * 1000.0 / Stopwatch.Frequency;
            if (ms < SlowRunMs)
                return;
            runLogs++;
            Log("AI慢执行", ms, troop, behaviour);
        }

        static void Log(string tag, double ms, Troop troop, TroopMissionBehaviour behaviour)
        {
            City target = behaviour != null ? behaviour.TargetCity : null;
            Sango.Log.Warning("[" + tag + "] " + ms.ToString("F2") + "ms"
                + " 部队=" + (troop != null ? troop.Name : "?")
                + " mission=" + (troop != null ? ((MissionType)troop.missionType).ToString() : "?")
                + " behaviour=" + (behaviour != null ? behaviour.GetType().Name : "null")
                + " target=" + (target != null ? target.Name : "-")
                + " cell=(" + (troop != null && troop.cell != null ? troop.cell.x + "," + troop.cell.y : "?") + ")"
                + " moveRange=" + (troop != null && troop.MoveRange != null ? troop.MoveRange.Count : 0)
                + " plan=" + (troop != null && troop.routePlan != null)
                + " action=" + (behaviour != null && behaviour.HasPriorityAction));
        }
    }
}
