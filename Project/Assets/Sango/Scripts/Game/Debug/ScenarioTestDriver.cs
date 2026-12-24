/*
 * 文件名：ScenarioTestDriver.cs
 * 描述：剧本自动测试驱动。
 *
 * 用法：在 SaveRootPath/Test/scenario_test_plan.json 放置测试计划后启动游戏，
 * 驱动会自动读档、按计划推进回合、采集错误与协作统计，并输出 JSON 报告。
 */

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Sango.Core
{
    /// <summary>剧本自动测试驱动（运行时）。</summary>
    public class ScenarioTestDriver : MonoBehaviour
    {
        static ScenarioTestDriver instance;

        public static bool IsRunning { get; private set; }
        public static string ProgressText { get; private set; } = string.Empty;

        ScenarioTestPlan plan;
        int startTurn;
        int lastTurn;
        int lastForceId;
        int lastSampleErrorCount;
        float beginRealtime;
        float lastProgressRealtime;
        float lastSampleRealtime;
        double loadStart, readyMs;
        List<AIPerfSample> initialPerf;
        bool finished;

        readonly List<TurnSample> samples = new List<TurnSample>();

        public sealed class TurnSample
        {
            public int turn;
            public string date;
            public int forceCount;
            public int cityCount;
            public int troopCount;
            public int personCount;
            public double seconds;
            public int newErrors;
            public CooperationStats cooperation;
            public RoutePlanStats routePlan;
        }

        /// <summary>专项夹具的执行结果。</summary>
        public sealed class TempoFixtureReport
        {
            public bool yieldTriggered;
            public bool escortTriggered;
            public string summary;
        }

        /// <summary>一个 AI 计时阶段的性能样本。</summary>
        public sealed class AIPerfSample
        {
            public string phase;
            public long calls;
            public double avgMs;
            public double maxMs;
            public double p95Ms, p99Ms;
            public int overflow;
        }

        public sealed class TestReport
        {
            public bool passed;
            public string reason;
            public string dataPath;
            public string mode;
            public int seed;
            public int startTurn;
            public int endTurn;
            public int turnsRequested;
            public int turnsCompleted;
            public double elapsedSeconds;
            public int errorCount;
            public int ignoredErrorCount;
            public int warningCount;
            public bool cooperationExpected;
            public int minMultiTroopPlans;
            public int minAssaultPlans;
            public CooperationStats cooperation;
            public FieldTempoStats fieldTempo;
            public DisplacementStats displacement;
            public StratagemStats stratagem;
            public RoutePlanStats routePlan;
            public TempoFixtureReport tempoFixture;
            public List<AIPerfSample> perf;
            public double loadToReadyMs;
            public List<AIPerfSample> startupPerf;
            public string aiMode;
            public int orderedMoves, arrivals, combatMoves, settledExchanges, droppedExchanges;
            public int ranked, templateWins, noTeam, shadowDifferences;
            public List<TurnSample> turns;
            public List<ScenarioTestLogEntry> errors;
        }

        public static string PlanPath
        {
            get { return (Sango.Path.SaveRootPath + "/Test/scenario_test_plan.json").Replace("\\", "/"); }
        }

        /// <summary>游戏启动完成后调用：读取计划并自动开始。</summary>
        public static void InitFromPrefsAndPlan()
        {
            ScenarioTestMode.InitFromPrefs();
            TryAutoStartFromPlan();
        }

        public static void TryAutoStartFromPlan()
        {
            if (IsRunning)
                return;

            ScenarioTestPlan loaded = ScenarioTestPlan.Load(PlanPath);
            if (loaded == null || !loaded.enabled)
                return;
            if (string.IsNullOrEmpty(loaded.dataPath))
            {
                Sango.Log.Error("[剧本测试] 测试计划缺少 dataPath：" + PlanPath);
                return;
            }

            string dataPath = ScenarioTestPlan.ResolvePath(loaded.dataPath);
            if (!File.Exists(dataPath))
            {
                Sango.Log.Error("[剧本测试] 测试数据不存在：" + dataPath);
                return;
            }

            ScenarioTestMode.SetEnabled(true, false);
            ScenarioTestMode.AdvanceMode = loaded.ParseMode();
            ScenarioTestMode.AutoConfirmDialogs = loaded.autoConfirmDialogs;
            ScenarioTestMode.IgnoreErrorKeywords = loaded.ignoreErrorKeywords ?? new string[0];
            if (loaded.seed >= 0)
                GameRandom.SetSeedOverride(loaded.seed);

            GameObject go = new GameObject("[ScenarioTestDriver]");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<ScenarioTestDriver>();
            instance.plan = loaded;
            instance.Begin(dataPath);
        }

        void Begin(string dataPath)
        {
            IsRunning = true;
            BattleLearning.StartSimulation(plan.exportFormationSelfPlay);
            finished = false;
            beginRealtime = Time.realtimeSinceStartup;
            ProgressText = "准备加载测试数据...";
            StartCoroutine(RunRoutine(dataPath));
        }

        IEnumerator RunRoutine(string dataPath)
        {
            ScenarioTestMode.ClearLogCounters();
            ScenarioTestMode.StartLogCapture();
            Sango.Log.Warning("[剧本测试] 开始读取测试数据：" + dataPath);

            // 等主菜单稳定一帧再读档
            yield return null;
            yield return null;

            try
            {
                Sango.Core.Player.Player player = GameSystem.GetSystem<Sango.Core.Player.Player>();
                if (player == null)
                {
                    Finish(false, "找不到 Player 系统（GameSystemManager 未初始化）");
                    yield break;
                }
                loadStart = Time.realtimeSinceStartupAsDouble;
                player.LoadFromPath(dataPath);
            }
            catch (Exception e)
            {
                Finish(false, "调用读档接口异常：" + e.GetType().Name + ": " + e.Message);
                yield break;
            }

            float loadDeadline = Time.realtimeSinceStartup + 180f;
            while (Scenario.Cur == null || !Scenario.Cur.IsAlive)
            {
                // 读档中途也可能已经拿到剧本对象：先记录真实起始回合，失败报告才不会误报 0
                if (Scenario.Cur != null && startTurn == 0)
                    startTurn = Scenario.Cur.Info.turnCount;
                if (Time.realtimeSinceStartup > loadDeadline)
                {
                    Finish(false, "读档超时（180 秒内未完成世界初始化）");
                    yield break;
                }
                if (plan.stopOnError && ScenarioTestMode.ErrorCount > 0)
                {
                    Finish(false, "读档阶段出现错误");
                    yield break;
                }
                yield return null;
            }

            // 再等一帧，让 Scenario.Start 内的首次 Run 结束
            yield return null;

            Scenario scenario = Scenario.Cur;
            startTurn = scenario.Info.turnCount;
            lastTurn = startTurn;
            lastForceId = scenario.CurRunForce != null ? scenario.CurRunForce.Id : 0;
            lastSampleErrorCount = ScenarioTestMode.ErrorCount;
            lastProgressRealtime = Time.realtimeSinceStartup;
            lastSampleRealtime = Time.realtimeSinceStartup;

            CooperationPlanner.ResetStats();
            FieldTempoPlanner.ResetStats();
            DisplacementPlanner.ResetStats();
            StratagemSelector.ResetStats();
            TroopRoutePlanService.ResetStats();
            TroopAIProfiler.ResetStats();
            readyMs = (Time.realtimeSinceStartupAsDouble - loadStart) * 1000.0;
            initialPerf = BuildPerfSamples();
            AIDiagnostics.ResetLifetime();
            if (plan.tempoFixtures)
                ScenarioTestTempoFixtures.Ensure(scenario);
            if (plan.turns > 0)
                ScenarioTestMode.StopTurn = startTurn + plan.turns;
            scenario.IsAlive = true;
            if (plan.ParseMode() == ScenarioTestAdvanceMode.Auto)
                scenario.PauseTrunCount = -1;

            SampleTurn(scenario, true);
            UpdateProgress(scenario);
            Sango.Log.Warning("[剧本测试] 世界加载完成，起始回合 " + startTurn + "，目标推进 " + plan.turns + " 回合");

            while (!finished)
            {
                float now = Time.realtimeSinceStartup;
                if (now - beginRealtime > plan.timeoutSeconds)
                {
                    Finish(false, "整体超时（" + plan.timeoutSeconds + " 秒）");
                    yield break;
                }
                if (plan.stopOnError && ScenarioTestMode.ErrorCount > 0)
                {
                    Finish(false, "运行期间出现 Error/Exception");
                    yield break;
                }

                Scenario cur = Scenario.Cur;
                if (cur == null)
                {
                    Finish(false, "剧本已被关闭");
                    yield break;
                }

                if (cur.Info.turnCount != lastTurn)
                {
                    lastTurn = cur.Info.turnCount;
                    lastProgressRealtime = now;
                    if (plan.tempoFixtures)
                        ScenarioTestTempoFixtures.Ensure(cur);
                    bool sampled = SampleTurn(cur, false);
                    if (sampled && plan.saveEveryTurns > 0)
                    {
                        int done = cur.Info.turnCount - startTurn;
                        if (done > 0 && done % plan.saveEveryTurns == 0)
                            SaveSnapshot(cur, done);
                    }
                }

                int forceId = cur.CurRunForce != null ? cur.CurRunForce.Id : 0;
                if (forceId != lastForceId)
                {
                    lastForceId = forceId;
                    lastProgressRealtime = now;
                    if (plan.tempoFixtures)
                        ScenarioTestTempoFixtures.Ensure(cur);
                }
                if (plan.tempoFixtures)
                    ScenarioTestTempoFixtures.Pin();

                if (cur.Info.turnCount - startTurn >= plan.turns)
                {
                    Finish(true, null);
                    yield break;
                }
                if (ScenarioTestMode.Finished)
                {
                    Finish(true, null);
                    yield break;
                }

                if (plan.ParseMode() == ScenarioTestAdvanceMode.Auto
                    && now - lastProgressRealtime > plan.stallSeconds)
                {
                    Finish(false, "回合长时间无进展（" + plan.stallSeconds + " 秒）");
                    yield break;
                }

                UpdateProgress(cur);
                yield return null;
            }
        }

        bool SampleTurn(Scenario s, bool first)
        {
            if (s == null)
                return false;

            TurnSample sample = new TurnSample();
            sample.turn = s.Info.turnCount;
            sample.date = s.GetDateStr();
            s.forceSet.ForEach(f => { if (f != null && f.IsAlive) sample.forceCount++; });
            s.citySet.ForEach(c => { if (c != null && c.IsAlive) sample.cityCount++; });
            s.troopsSet.ForEach(t => { if (t != null && t.IsAlive) sample.troopCount++; });
            s.personSet.ForEach(p => { if (p != null && p.IsAlive) sample.personCount++; });
            sample.cooperation = CooperationPlanner.GetStatsCopy();
            sample.routePlan = TroopRoutePlanService.GetStatsCopy();

            if (first)
            {
                sample.seconds = 0;
                sample.newErrors = ScenarioTestMode.ErrorCount;
            }
            else
            {
                sample.seconds = Math.Round(Time.realtimeSinceStartup - lastSampleRealtime, 2);
                sample.newErrors = ScenarioTestMode.ErrorCount - lastSampleErrorCount;
            }

            lastSampleRealtime = Time.realtimeSinceStartup;
            lastSampleErrorCount = ScenarioTestMode.ErrorCount;
            samples.Add(sample);
            return true;
        }

        void SaveSnapshot(Scenario s, int turn)
        {
            try
            {
                string path = Sango.Path.SaveRootPath + "/Save/test_auto_turn" + turn + ".json";
                Scenario.WriteSaveSnapshotAsync(s.CreateSaveSnapshot(), path);
                Sango.Log.Warning("[剧本测试] 第 " + turn + " 回合测试存档：" + path);
            }
            catch (Exception e)
            {
                Sango.Log.Error("[剧本测试] 自动存档失败：" + e);
            }
        }

        void UpdateProgress(Scenario s)
        {
            int done = s != null ? s.Info.turnCount - startTurn : 0;
            ProgressText = "自动测试：回合 " + done + "/" + plan.turns
                + "  错误 " + ScenarioTestMode.ErrorCount;
        }

        static List<AIPerfSample> BuildPerfSamples()
        {
            AIDiagnostics.FlushActiveFrame();
            List<AIPerfSample> list = new List<AIPerfSample>((int)AIDiagPhase.Count);
            for (int i = 0; i < (int)AIDiagPhase.Count; i++)
            {
                AIDiagPhase phase = (AIDiagPhase)i;
                AIPerfSample sample = new AIPerfSample();
                sample.phase = phase.ToString();
                // 报告用整轮累计：AIDiagnostics 每 10 回合会为摘要清空分区间累计，
                // 若沿用 GetCallCount/Average/Max，末尾报告只剩最后一个区间，会漏掉整轮尖峰。
                sample.calls = AIDiagnostics.GetLifetimeCallCount(phase);
                sample.avgMs = AIDiagnostics.GetLifetimeAverageMs(phase);
                sample.maxMs = AIDiagnostics.GetLifetimeMaxMs(phase);
                sample.p95Ms = AIDiagnostics.Percentile(phase, 95);
                sample.p99Ms = AIDiagnostics.Percentile(phase, 99);
                sample.overflow = AIDiagnostics.Overflow(phase);
                list.Add(sample);
            }
            return list;
        }

        void Finish(bool completed, string failure)
        {
            if (finished)
                return;
            finished = true;
            IsRunning = false;

            Scenario s = Scenario.Cur;
            int endTurn = s != null ? s.Info.turnCount : lastTurn;
            int turnsCompleted = Math.Max(0, endTurn - startTurn);
            string reason = failure;

            bool passed = completed && string.IsNullOrEmpty(failure) && ScenarioTestMode.ErrorCount == 0;
            if (passed && plan.expectCooperation)
            {
                CooperationStats cs = CooperationPlanner.Stats;
                if (cs.multiTroopPlans < plan.minMultiTroopPlans
                    || cs.assaultPlans < plan.minAssaultPlans)
                {
                    passed = false;
                    reason = "协作计划不足：多部队计划=" + cs.multiTroopPlans
                        + "（要求 " + plan.minMultiTroopPlans + "），进攻阶段计划="
                        + cs.assaultPlans + "（要求 " + plan.minAssaultPlans + "）";
                }
            }

            if (passed && plan.minRetreatFirst > 0 && FieldTempoPlanner.Stats.retreatFirst < plan.minRetreatFirst)
            {
                passed = false;
                reason = "撤退先行不足：" + FieldTempoPlanner.Stats.retreatFirst
                    + "（要求 " + plan.minRetreatFirst + "）";
            }
            if (passed && plan.minYieldOrders > 0 && FieldTempoPlanner.Stats.yieldOrders < plan.minYieldOrders)
            {
                passed = false;
                reason = "通道让路不足：" + FieldTempoPlanner.Stats.yieldOrders
                    + "（要求 " + plan.minYieldOrders + "）";
            }
            if (passed && plan.minCoveredRetreatPlans > 0
                && CooperationPlanner.Stats.coveredRetreatPlans < plan.minCoveredRetreatPlans)
            {
                passed = false;
                reason = "掩护撤退计划不足：" + CooperationPlanner.Stats.coveredRetreatPlans
                    + "（要求 " + plan.minCoveredRetreatPlans + "）";
            }
            if (passed && plan.minSpecialPlans > 0)
            {
                CooperationStats cs = CooperationPlanner.Stats;
                int special = cs.rotationPlans + cs.controlChainPlans + cs.interdictPlans
                    + cs.supplyEscortPlans + cs.encirclePlans;
                if (special < plan.minSpecialPlans)
                {
                    passed = false;
                    reason = "专项协作计划不足：" + special + "（要求 " + plan.minSpecialPlans + "）";
                }
            }
            if (passed && plan.minDisplacementBonuses > 0
                && DisplacementPlanner.Stats.bonusesApplied < plan.minDisplacementBonuses)
            {
                passed = false;
                reason = "位移落点加权不足：" + DisplacementPlanner.Stats.bonusesApplied
                    + "（要求 " + plan.minDisplacementBonuses + "）";
            }
            if (passed && plan.minStratagemPlans > 0
                && StratagemSelector.Stats.plansSelected < plan.minStratagemPlans)
            {
                passed = false;
                reason = "计策选择不足：" + StratagemSelector.Stats.plansSelected
                    + "（要求 " + plan.minStratagemPlans + "）";
            }
            if (passed && plan.minSupplyEscortPlans > 0
                && CooperationPlanner.Stats.supplyEscortPlans < plan.minSupplyEscortPlans)
            {
                passed = false;
                reason = "护航计划不足：" + CooperationPlanner.Stats.supplyEscortPlans
                    + "（要求 " + plan.minSupplyEscortPlans + "）";
            }
            if (passed && (plan.minPlanSteps > 0 || plan.maxRouteMissRatio >= 0))
            {
                RoutePlanStats routeStats = TroopRoutePlanService.Stats;
                if (plan.minPlanSteps > 0 && routeStats.planSteps < plan.minPlanSteps)
                {
                    passed = false;
                    reason = "行军路线推进不足：" + routeStats.planSteps
                        + "（要求 " + plan.minPlanSteps + "）";
                }
                else if (plan.maxRouteMissRatio >= 0)
                {
                    int attempts = routeStats.planSteps + routeStats.approachSteps + routeStats.misses;
                    double ratio = attempts > 0 ? (double)routeStats.misses / attempts : 0;
                    if (ratio > plan.maxRouteMissRatio)
                    {
                        passed = false;
                        reason = "行军路线回退率过高：" + ratio.ToString("P1")
                            + "（上限 " + plan.maxRouteMissRatio.ToString("P1") + "）";
                    }
                }
            }

            if (string.IsNullOrEmpty(reason))
                reason = passed ? "测试通过" : "测试失败";

            TestReport report = new TestReport
            {
                passed = passed,
                reason = reason,
                dataPath = plan.dataPath,
                mode = plan.mode,
                seed = plan.seed,
                startTurn = startTurn,
                endTurn = endTurn,
                turnsRequested = plan.turns,
                turnsCompleted = turnsCompleted,
                elapsedSeconds = Math.Round(Time.realtimeSinceStartup - beginRealtime, 2),
                errorCount = ScenarioTestMode.ErrorCount,
                ignoredErrorCount = ScenarioTestMode.IgnoredErrorCount,
                warningCount = ScenarioTestMode.WarningCount,
                cooperationExpected = plan.expectCooperation,
                minMultiTroopPlans = plan.minMultiTroopPlans,
                minAssaultPlans = plan.minAssaultPlans,
                cooperation = CooperationPlanner.GetStatsCopy(),
                fieldTempo = FieldTempoPlanner.GetStatsCopy(),
                displacement = DisplacementPlanner.GetStatsCopy(),
                stratagem = StratagemSelector.GetStatsCopy(),
                routePlan = TroopRoutePlanService.GetStatsCopy(),
                tempoFixture = plan.tempoFixtures
                    ? new TempoFixtureReport
                    {
                        yieldTriggered = FieldTempoPlanner.Stats.yieldOrders > 0,
                        escortTriggered = CooperationPlanner.Stats.supplyEscortPlans > 0,
                        summary = ScenarioTestTempoFixtures.Summary,
                    }
                    : null,
                perf = BuildPerfSamples(),
                loadToReadyMs = readyMs,
                startupPerf = initialPerf,
                aiMode = AIConfig.Instance.aiPlanningMode,
                ranked = TeamPlanner.decisions,
                templateWins = TeamPlanner.templatePicks,
                noTeam = TeamPlanner.rejected,
                shadowDifferences = TeamPlanner.shadowDifferences,
                orderedMoves = Scenario.Cur?.aiPlanning?.ordered ?? 0,
                arrivals = Scenario.Cur?.aiPlanning?.arrived ?? 0,
                combatMoves = Scenario.Cur?.aiPlanning?.fielded ?? 0,
                settledExchanges = Scenario.Cur?.aiPlanning?.settled ?? 0,
                droppedExchanges = Scenario.Cur?.aiPlanning?.dropped ?? 0,
                turns = samples,
                errors = new List<ScenarioTestLogEntry>(ScenarioTestMode.GetErrors()),
            };

            WriteReport(report);

            string summary = "[剧本测试] " + (passed ? "通过" : "失败")
                + " | 回合 " + turnsCompleted + "/" + plan.turns
                + " | 错误 " + report.errorCount
                + "（忽略 " + report.ignoredErrorCount + "）"
                + " | 协作计划 " + report.cooperation.multiTroopPlans
                + "（进攻 " + report.cooperation.assaultPlans
                + "，完成 " + report.cooperation.completedPlans + "）"
                + " | 撤退先行 " + report.fieldTempo.retreatFirst
                + " / 让路 " + report.fieldTempo.yieldOrders
                + " / 专项 " + (report.cooperation.coveredRetreatPlans + report.cooperation.rotationPlans
                    + report.cooperation.controlChainPlans + report.cooperation.interdictPlans
                    + report.cooperation.supplyEscortPlans + report.cooperation.encirclePlans)
                + " / 位移 " + report.displacement.bonusesApplied
                + " / 计策 " + report.stratagem.plansSelected
                + " | " + reason;
            if (passed)
                Sango.Log.Warning(summary);
            else
                Sango.Log.Error(summary);

            // 行军路线计划：固定路线 / 多跳走廊 / 回退次数（0 回退 = 走廊完全接管，未跑全图 A*）
            Sango.Log.Warning("[剧本测试] 行军路线 " + TroopRoutePlanService.StatsText);

            // 计划保留，便于下次重复跑同一用例；不需要时用"停用自动测试计划"菜单关闭
            ScenarioTestMode.StopTurn = -1;
            GameRandom.ClearSeedOverride();

#if UNITY_EDITOR
            if (plan.stopEditorOnFinish && Application.isPlaying)
            {
                EditorApplication.delayCall += () =>
                {
                    if (EditorApplication.isPlaying)
                        EditorApplication.isPlaying = false;
                };
            }
#endif
        }

        void WriteReport(TestReport report)
        {
            var selfPlay=BattleLearning.FinishSimulation();
            try
            {
                string path = string.IsNullOrEmpty(plan.reportPath)
                    ? Sango.Path.SaveRootPath + "/Logs/scenario_test_report.json"
                    : ScenarioTestPlan.ResolvePath(plan.reportPath);
                string dir = System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllText(path, JsonConvert.SerializeObject(report, Formatting.Indented),
                    new UTF8Encoding(false));
                if(report.passed && selfPlay!=null && selfPlay.rows.Count>0)
                    System.IO.File.WriteAllText(path+".selfplay.json", JsonConvert.SerializeObject(selfPlay),
                        new UTF8Encoding(false));
                Sango.Log.Warning("[剧本测试] 报告已写入：" + path);
            }
            catch (Exception e)
            {
                Sango.Log.Error("[剧本测试] 写入报告失败：" + e);
            }
        }
    }
}
