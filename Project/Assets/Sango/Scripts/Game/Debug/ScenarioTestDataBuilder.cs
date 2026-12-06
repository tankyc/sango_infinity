/*
 * 文件名：ScenarioTestDataBuilder.cs
 * 描述：测试剧本/存档数据生成。
 *
 * 只改写 JSON 顶层的 Info 节点，其余数据原样保留；
 * 默认清空 playerForceList（无玩家 = 全 AI），用于观察 AI 行为。
 */

using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Sango.Core
{
    /// <summary>生成测试存档时的可选项。</summary>
    public sealed class ScenarioTestSaveOptions
    {
        public string name = "剧情测试存档";
        /// <summary>是否清空玩家势力（true = 上帝模式 / 全 AI）。</summary>
        public bool clearPlayers = true;
        /// <summary>起始日期；负数表示保持原值。</summary>
        public int year = -1;
        public int month = -1;
        public int day = -1;
        /// <summary>起始回合号；负数表示保持原值。</summary>
        public int turnCount = -1;
        /// <summary>是否清空当前行动势力（从回合队列重新开始）。</summary>
        public bool resetCurrentForce = true;
    }

    /// <summary>测试数据生成工具（运行时可调用，编辑器工具共用）。</summary>
    public static class ScenarioTestDataBuilder
    {
        /// <summary>
        /// 从一份现有存档复制出测试存档，并改写 Info 节点。
        /// </summary>
        /// <returns>成功返回 true；失败时 error 带原因。</returns>
        public static bool CreateTestSave(string sourcePath, string destPath,
            ScenarioTestSaveOptions options, out string error)
        {
            error = null;
            if (!File.Exists(sourcePath))
            {
                error = "源存档不存在：" + sourcePath;
                return false;
            }

            try
            {
                JObject root = JObject.Parse(File.ReadAllText(sourcePath));
                JObject info = root["Info"] as JObject;
                if (info == null)
                {
                    error = "存档缺少 Info 节点：" + sourcePath;
                    return false;
                }

                if (options == null)
                    options = new ScenarioTestSaveOptions();

                if (options.clearPlayers)
                    info["playerForceList"] = new JArray();
                if (!string.IsNullOrEmpty(options.name))
                    info["name"] = options.name;
                if (options.year >= 0)
                    info["year"] = options.year;
                if (options.month >= 0)
                    info["month"] = options.month;
                if (options.day >= 0)
                    info["day"] = options.day;
                if (options.turnCount >= 0)
                    info["turnCount"] = options.turnCount;
                if (options.resetCurrentForce)
                {
                    info["curForceId"] = 0;
                    info["curForceName"] = string.Empty;
                }

                info["isSave"] = true;
                info["dateTime"] = DateTime.Now.ToFileTime();

                string dir = System.IO.Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(dir))
                    System.IO.Directory.CreateDirectory(dir);

                System.IO.File.WriteAllText(destPath, root.ToString(Formatting.None), new UTF8Encoding(false));
                return true;
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        /// <summary>生成一份默认的 AI 部队协作测试计划。</summary>
        public static ScenarioTestPlan CreateCooperationPlan(string dataPath, string reportPath, int turns)
        {
            ScenarioTestPlan plan = new ScenarioTestPlan();
            plan.enabled = true;
            plan.dataPath = dataPath;
            plan.turns = turns;
            plan.mode = "auto";
            plan.seed = 20261205;
            plan.timeoutSeconds = Math.Max(300f, turns * 20f);
            plan.stallSeconds = 60f;
            plan.stopOnError = true;
            plan.autoConfirmDialogs = true;
            plan.saveEveryTurns = 0;
            plan.reportPath = reportPath;
            plan.expectCooperation = true;
            plan.minMultiTroopPlans = 1;
            plan.minAssaultPlans = 1;
            plan.stopEditorOnFinish = true;
            return plan;
        }
    }
}
