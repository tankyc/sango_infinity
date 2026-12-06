/*
 * 文件名：ScenarioTestMode.cs
 * 描述：剧本测试模式（单步推进 / 无玩家观察 / 测试日志采集）。
 *
 * 设计原则：
 *   · 开关关闭时，对现有回合流程零影响；
 *   · 单步推进复用 Scenario.PauseTrunCount 现有暂停机制；
 *   · 不引入新的回合驱动，只在本回合/本势力结束后挂起。
 */

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sango.Core
{
    /// <summary>测试推进方式。</summary>
    public enum ScenarioTestAdvanceMode
    {
        /// <summary>自动连续推进。</summary>
        Auto = 0,
        /// <summary>每完成一个完整回合暂停一次。</summary>
        StepTurn = 1,
        /// <summary>每完成一个势力的行动暂停一次。</summary>
        StepForce = 2,
    }

    /// <summary>一条测试期间捕获的错误日志。</summary>
    public sealed class ScenarioTestLogEntry
    {
        public string time;
        public int turn;
        public string condition;
        public string stack;
        /// <summary>是否属于测试计划配置的忽略项（如编辑器 AssetBundle 提示）。</summary>
        public bool ignored;
    }

    /// <summary>剧本测试模式（运行时静态状态）。</summary>
    public static class ScenarioTestMode
    {
        const string PrefsKey = "ScenarioTestMode.Enabled";

        public static bool Enabled { get; private set; }
        public static ScenarioTestAdvanceMode AdvanceMode { get; set; } = ScenarioTestAdvanceMode.Auto;
        public static bool AutoConfirmDialogs { get; set; }
        /// <summary>达到该回合后自动结束；-1 表示不限制。</summary>
        public static int StopTurn { get; set; } = -1;
        public static bool Finished { get; private set; }

        /// <summary>单步"下一势力"是否处于等待点击状态。</summary>
        public static bool ForceStepBlocked { get; private set; }

        static int errorCount;
        static int ignoredErrorCount;
        static int warningCount;
        static bool logSubscribed;

        /// <summary>测试计划配置的忽略关键字：命中时不判定为失败。</summary>
        public static string[] IgnoreErrorKeywords = new string[0];
        static readonly List<ScenarioTestLogEntry> errorEntries = new List<ScenarioTestLogEntry>(32);
        static volatile int currentTurn = -1;

        public static int ErrorCount { get { return errorCount; } }
        public static int IgnoredErrorCount { get { return ignoredErrorCount; } }
        public static int WarningCount { get { return warningCount; } }

        /// <summary>启动时读取上次的开关状态。</summary>
        public static void InitFromPrefs()
        {
            if (PlayerPrefs.GetInt(PrefsKey, 0) == 1)
                SetEnabled(true, false);
        }

        public static void SetEnabled(bool enabled, bool persist = true)
        {
            if (Enabled == enabled)
                return;

            Enabled = enabled;
            if (persist)
                PlayerPrefs.SetInt(PrefsKey, enabled ? 1 : 0);

            if (enabled)
            {
                ResetRuntime();
                StartLogCapture();
                ApplyTestAIConfig();
                ScenarioTestOverlay.Ensure();
                Sango.Log.Warning("[剧本测试] 测试模式已开启（F8 暂停/继续，F9 下一势力，F10 下一回合）");
            }
            else
            {
                Finished = false;
                ForceStepBlocked = false;
                ResumeScenarioIfPaused();
                StopLogCapture();
                ScenarioTestOverlay.Destroy();
                Sango.Log.Warning("[剧本测试] 测试模式已关闭");
            }
        }

        /// <summary>测试模式下强制打开 AI 协作/诊断相关开关。</summary>
        public static void ApplyTestAIConfig()
        {
            AIConfig cfg = AIConfig.Instance;
            if (cfg == null)
                return;
            cfg.aiDiagnostics = true;
            cfg.useWorldSnapshot = true;
            cfg.useFrontPlanner = true;
            cfg.useTargetReservation = true;
            cfg.useCooperationPlanner = true;
        }

        public static void ResetRuntime()
        {
            Finished = false;
            ForceStepBlocked = false;
            StopTurn = -1;
            AdvanceMode = ScenarioTestAdvanceMode.Auto;
        }

        /// <summary>当前是否暂停状态（Scenario.IsAlive=false 或单步等待）。</summary>
        public static bool IsPaused
        {
            get
            {
                Scenario s = Scenario.Cur;
                return s == null || !s.IsAlive || ForceStepBlocked;
            }
        }

        public static void Pause()
        {
            Scenario s = Scenario.Cur;
            if (s != null)
                s.IsAlive = false;
        }

        /// <summary>从暂停恢复为自动推进。</summary>
        public static void Resume()
        {
            Scenario s = Scenario.Cur;
            if (s == null)
                return;
            s.IsAlive = true;
            s.PauseTrunCount = -1;
            ForceStepBlocked = false;
        }

        /// <summary>精确推进一个完整回合（单步回合）。</summary>
        public static void NextTurn()
        {
            Scenario s = Scenario.Cur;
            if (s == null)
                return;
            s.IsAlive = true;
            s.PauseTrunCount = s.Info.turnCount + 1;
            ForceStepBlocked = false;
        }

        /// <summary>解除"下一势力"等待。</summary>
        public static void NextForce()
        {
            Scenario s = Scenario.Cur;
            if (s == null)
                return;
            s.IsAlive = true;
            ForceStepBlocked = false;
        }

        /// <summary>切换到自动连续推进。</summary>
        public static void ResumeAuto()
        {
            AdvanceMode = ScenarioTestAdvanceMode.Auto;
            Resume();
        }

        /// <summary>一次完整回合结束时由 Scenario.Run 调用。</summary>
        public static void NotifyTurnCompleted(Scenario scenario)
        {
            if (!Enabled || scenario == null)
                return;

            if (StopTurn >= 0 && scenario.Info.turnCount >= StopTurn)
            {
                Finished = true;
                scenario.IsAlive = false;
                Sango.Log.Warning("[剧本测试] 已达到目标回合 " + StopTurn + "，自动停止");
                return;
            }

            if (AdvanceMode == ScenarioTestAdvanceMode.StepTurn)
                scenario.PauseTrunCount = scenario.Info.turnCount;
        }

        /// <summary>当前势力行动结束，是否需要挂起等待"下一势力"。</summary>
        public static bool ShouldBlockAfterForce()
        {
            return Enabled && AdvanceMode == ScenarioTestAdvanceMode.StepForce;
        }

        public static void NotifyForceCompleted()
        {
            ForceStepBlocked = true;
        }

        /// <summary>Scenario.RunForces 入口判断：等待"下一势力"时不再出队。</summary>
        public static bool IsForceStepBlocked
        {
            get { return Enabled && AdvanceMode == ScenarioTestAdvanceMode.StepForce && ForceStepBlocked; }
        }

        /// <summary>GameDialog 是否应该跳过界面直接确认。</summary>
        public static bool ShouldAutoConfirmDialog
        {
            get { return Enabled && AutoConfirmDialogs && Scenario.Cur != null; }
        }

        public static void SetCurrentTurn(int turn)
        {
            currentTurn = turn;
        }

        static bool IsIgnoredError(string condition)
        {
            if (string.IsNullOrEmpty(condition) || IgnoreErrorKeywords == null)
                return false;
            for (int i = 0; i < IgnoreErrorKeywords.Length; i++)
            {
                string key = IgnoreErrorKeywords[i];
                if (!string.IsNullOrEmpty(key) && condition.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        public static ScenarioTestLogEntry[] GetErrors()
        {
            lock (errorEntries)
                return errorEntries.ToArray();
        }

        public static void ClearLogCounters()
        {
            errorCount = 0;
            ignoredErrorCount = 0;
            warningCount = 0;
            lock (errorEntries)
                errorEntries.Clear();
        }

        public static void StartLogCapture()
        {
            if (logSubscribed)
                return;
            logSubscribed = true;
            Application.logMessageReceivedThreaded += OnLogMessage;
        }

        public static void StopLogCapture()
        {
            if (!logSubscribed)
                return;
            logSubscribed = false;
            Application.logMessageReceivedThreaded -= OnLogMessage;
        }

        static void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Warning)
            {
                System.Threading.Interlocked.Increment(ref warningCount);
                return;
            }
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert)
                return;

            bool ignored = IsIgnoredError(condition);
            if (ignored)
                System.Threading.Interlocked.Increment(ref ignoredErrorCount);
            else
                System.Threading.Interlocked.Increment(ref errorCount);

            ScenarioTestLogEntry entry = new ScenarioTestLogEntry
            {
                time = DateTime.Now.ToString("HH:mm:ss"),
                turn = currentTurn,
                condition = condition,
                stack = stackTrace,
                ignored = ignored,
            };
            lock (errorEntries)
            {
                errorEntries.Add(entry);
                if (errorEntries.Count > 100)
                    errorEntries.RemoveAt(0);
            }
        }

        /// <summary>暂停状态下关闭测试模式时，把剧本从"暂停"里放出来。</summary>
        static void ResumeScenarioIfPaused()
        {
            Scenario s = Scenario.Cur;
            if (s == null)
                return;
            if (!s.IsAlive)
                s.IsAlive = true;
            if (s.PauseTrunCount == s.Info.turnCount)
                s.PauseTrunCount = -1;
        }
    }
}
