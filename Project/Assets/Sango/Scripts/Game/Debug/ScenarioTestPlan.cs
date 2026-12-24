/*
 * 文件名：ScenarioTestPlan.cs
 * 描述：剧本自动测试计划（可被编辑器工具或 AI 生成/修改）。
 */

using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace Sango.Core
{
    /// <summary>一份剧本自动测试计划。</summary>
    [Serializable]
    public class ScenarioTestPlan
    {
        /// <summary>是否启用。运行结束后驱动会把它改回 false，避免下次启动重复跑。</summary>
        public bool enabled = true;
        // Explicitly opt into local, isolated AI vs AI training export. Never uploaded automatically.
        public bool exportFormationSelfPlay;
        /// <summary>测试数据：存档 JSON 的绝对路径（或相对 SaveRootPath 的路径）。</summary>
        public string dataPath;
        /// <summary>要推进的回合数。</summary>
        public int turns = 30;
        /// <summary>推进方式：auto / stepTurn / stepForce。</summary>
        public string mode = "auto";
        /// <summary>固定随机种子；负数表示不固定。</summary>
        public int seed = -1;
        /// <summary>整体超时（秒）。</summary>
        public float timeoutSeconds = 900f;
        /// <summary>自动推进时，超过该秒数没有回合/势力进展视为卡死。</summary>
        public float stallSeconds = 60f;
        /// <summary>出现 Error/Exception 立即结束并判定失败。</summary>
        public bool stopOnError = true;
        /// <summary>命中这些关键字的错误不算测试失败（编辑器专用提示等）。</summary>
        public string[] ignoreErrorKeywords = new string[]
        {
            "could not be loaded in the Editor because it was built without type trees",
        };
        /// <summary>自动确认剧情对话，避免等待点击。</summary>
        public bool autoConfirmDialogs = true;
        /// <summary>每隔 N 回合自动存一份测试档；0 表示不存。</summary>
        public int saveEveryTurns = 0;
        /// <summary>报告输出路径；为空时使用 SaveRootPath/Logs/scenario_test_report.json。</summary>
        public string reportPath;
        /// <summary>是否要求出现部队协作计划（协作测试用）。</summary>
        public bool expectCooperation;
        /// <summary>至少生成多少条多部队协作计划。</summary>
        public int minMultiTroopPlans = 1;
        /// <summary>至少多少条协作计划进入进攻阶段。</summary>
        public int minAssaultPlans = 1;

        // ---- 战场节奏 / 位移 / 计策层的验收下限（0 表示不断言） ----
        /// <summary>至少多少支部队被判定为"撤退先行"。</summary>
        public int minRetreatFirst;
        /// <summary>至少多少条让路命令。</summary>
        public int minYieldOrders;
        /// <summary>至少多少条掩护撤退计划。</summary>
        public int minCoveredRetreatPlans;
        /// <summary>至少多少条换防 / 控制链 / 截辎重 / 护航 / 围歼计划。</summary>
        public int minSpecialPlans;
        /// <summary>至少多少次位移落点加权。</summary>
        public int minDisplacementBonuses;
        /// <summary>至少多少条计策偏好。</summary>
        public int minStratagemPlans;
        /// <summary>至少多少条运输护航计划。</summary>
        public int minSupplyEscortPlans;

        // ---- 行军路线计划（固定走廊）的验收下限 ----
        /// <summary>至少多少次“沿走廊推进”（0 表示不断言）。</summary>
        public int minPlanSteps;
        /// <summary>计划回退率上限（&lt;0 表示不断言；建议 0.05）。</summary>
        public double maxRouteMissRatio = -1;

        /// <summary>
        /// 启用测试夹具：强制摆出"器械让路"与"运输护航"的边界条件。
        /// 仅专项测试使用，普通回归保持 false。
        /// </summary>
        public bool tempoFixtures;

        /// <summary>结束后自动退出 Play 模式（仅编辑器）。</summary>
        public bool stopEditorOnFinish = true;

        public ScenarioTestAdvanceMode ParseMode()
        {
            switch ((mode ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "stepturn":
                case "step_turn":
                case "turn":
                    return ScenarioTestAdvanceMode.StepTurn;
                case "stepforce":
                case "step_force":
                case "force":
                    return ScenarioTestAdvanceMode.StepForce;
                default:
                    return ScenarioTestAdvanceMode.Auto;
            }
        }

        /// <summary>把相对路径解析成以 SaveRootPath 为根的绝对路径。</summary>
        public static string ResolvePath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return path;
            if (System.IO.Path.IsPathRooted(path))
                return path.Replace("\\", "/");
            return (Sango.Path.SaveRootPath + "/" + path).Replace("\\", "/");
        }

        public static ScenarioTestPlan Load(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                    return null;
                return JsonConvert.DeserializeObject<ScenarioTestPlan>(File.ReadAllText(path));
            }
            catch (Exception e)
            {
                Sango.Log.Error("[剧本测试] 读取测试计划失败：" + path + "\n" + e);
                return null;
            }
        }

        public bool Save(string path)
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllText(path, JsonConvert.SerializeObject(this, Formatting.Indented),
                    new UTF8Encoding(false));
                return true;
            }
            catch (Exception e)
            {
                Sango.Log.Error("[剧本测试] 写入测试计划失败：" + path + "\n" + e);
                return false;
            }
        }
    }
}
