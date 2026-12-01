/*
 * 文件名：AIDecisionScheduler.cs
 * 描述：AI 帧预算调度器（方案 6.2）。
 *
 * 背景：现有 DoAI 是"算完再返回 true / 未完成返回 false"的伪协程，
 *       调用链本身已经支持跨帧续跑。本调度器只提供"本帧时间预算是否已超"的判定，
 *       让重决策循环在超预算时安全地返回 false，把剩余工作推到下一帧，
 *       从而把 AI 单帧 CPU 控制在 aiFrameBudgetMs 以内。
 *
 * 注意：只应在"重复执行无副作用"的循环里使用（例如 CorpsAI.AITroops 逐支部队执行，
 *       已行动的部队 ActionOver 会被过滤掉，重跑安全）。
 */

using System.Diagnostics;

namespace Sango.Core
{
    /// <summary>帧预算调度器（单线程前提）。</summary>
    public static class AIDecisionScheduler
    {
        static long frameStartTicks;
        static int frameStamp = -1;
        static int lastFrameCount = -1;

        /// <summary>是否启用帧预算。</summary>
        public static bool Enabled
        {
            get
            {
                AIConfig cfg = AIConfig.Instance;
                return cfg != null && cfg.useFrameBudget && cfg.aiFrameBudgetMs > 0;
            }
        }

        /// <summary>每帧开始时调用（Scenario.Run 入口）。</summary>
        public static void BeginFrame()
        {
            if (!Enabled)
                return;
            // 同一 Unity 帧内多次调用共享起点；跨帧时重置。
            int frame = UnityEngine.Time.frameCount;
            if (frame == lastFrameCount && frameStartTicks != 0)
                return;
            lastFrameCount = frame;
            frameStartTicks = Stopwatch.GetTimestamp();
            frameStamp++;
        }

        /// <summary>本帧是否已经超出预算。</summary>
        public static bool ShouldYield()
        {
            if (!Enabled)
                return false;
            if (frameStartTicks == 0)
                return false;
            long elapsed = Stopwatch.GetTimestamp() - frameStartTicks;
            double ms = elapsed * 1000.0 / Stopwatch.Frequency;
            return ms >= AIConfig.Instance.aiFrameBudgetMs;
        }

        /// <summary>当前帧已耗时（毫秒）。</summary>
        public static double ElapsedMs()
        {
            if (frameStartTicks == 0)
                return 0;
            return (Stopwatch.GetTimestamp() - frameStartTicks) * 1000.0 / Stopwatch.Frequency;
        }

        /// <summary>强制重置帧起点（例如动画播放完毕、切场景）。</summary>
        public static void ResetFrame()
        {
            frameStartTicks = Stopwatch.GetTimestamp();
        }

        internal static int FrameStamp { get { return frameStamp; } }
    }
}
