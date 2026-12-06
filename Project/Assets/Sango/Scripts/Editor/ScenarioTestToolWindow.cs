/*
 * 文件名：ScenarioTestToolWindow.cs
 * 描述：剧本测试工具（编辑器）。
 *
 * 功能：
 *   · 从现有存档生成"无玩家 / 全 AI"的测试存档；
 *   · 生成 AI 部队协作测试计划；
 *   · 一键进入 Play 模式自动跑测试。
 */

using System;
using System.IO;
using Sango.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Sango.EditorTools
{
    public class ScenarioTestToolWindow : EditorWindow
    {
        const string GameScenePath = "Assets/Game.unity";

        string sourceSave = "";
        string outputName = "save_ai_cooperation";
        bool clearPlayers = true;
        int year = -1;
        int month = -1;
        int day = -1;
        int turnCount = -1;
        int turns = 30;
        bool expectCooperation = true;
        int minCooperationPlans = 1;
        bool stopEditorOnFinish = true;
        Vector2 scroll;

        [MenuItem("Sango/测试/剧本测试工具")]
        public static void Open()
        {
            ScenarioTestToolWindow window = GetWindow<ScenarioTestToolWindow>("剧本测试工具");
            window.minSize = new Vector2(520, 420);
            window.Show();
        }

        [MenuItem("Sango/测试/生成 AI 部队协作用例")]
        public static void GenerateCooperationCaseMenu()
        {
            string source = DefaultSourceSave();
            if (string.IsNullOrEmpty(source))
            {
                EditorUtility.DisplayDialog("生成失败", "未找到可用存档，请先打开工具选择源存档。", "确定");
                return;
            }
            string error;
            string planPath;
            string dataPath;
            if (!GenerateCase(source, "save_ai_cooperation", true, 30, 1, true, out dataPath, out planPath, out error))
            {
                EditorUtility.DisplayDialog("生成失败", error, "确定");
                return;
            }
            Debug.Log("[剧本测试] 协作用例已生成\n存档: " + dataPath + "\n计划: " + planPath);
        }

        [MenuItem("Sango/测试/运行剧本测试")]
        public static void RunTestMenu()
        {
            RunPlan();
        }

        [MenuItem("Sango/测试/停用自动测试计划")]
        public static void DisablePlanMenu()
        {
            string planPath = PlanPath();
            ScenarioTestPlan plan = ScenarioTestPlan.Load(planPath);
            if (plan == null)
            {
                Debug.Log("[剧本测试] 没有可停用的测试计划：" + planPath);
                return;
            }
            plan.enabled = false;
            plan.Save(planPath);
            Debug.Log("[剧本测试] 已停用测试计划：" + planPath);
        }

        void OnEnable()
        {
            if (string.IsNullOrEmpty(sourceSave))
                sourceSave = DefaultSourceSave();
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);

            EditorGUILayout.LabelField("数据源", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            sourceSave = EditorGUILayout.TextField("源存档", sourceSave);
            if (GUILayout.Button("选择...", GUILayout.Width(70)))
            {
                string selected = EditorUtility.OpenFilePanel("选择源存档", SaveDirectory(), "json");
                if (!string.IsNullOrEmpty(selected))
                    sourceSave = selected.Replace("\\", "/");
            }
            EditorGUILayout.EndHorizontal();

            outputName = EditorGUILayout.TextField("输出存档名", outputName);
            clearPlayers = EditorGUILayout.Toggle("清空玩家（全 AI）", clearPlayers);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("起始状态（-1 保持原值）", EditorStyles.boldLabel);
            year = EditorGUILayout.IntField("年", year);
            month = EditorGUILayout.IntField("月", month);
            day = EditorGUILayout.IntField("日", day);
            turnCount = EditorGUILayout.IntField("回合号", turnCount);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("测试计划", EditorStyles.boldLabel);
            turns = EditorGUILayout.IntField("推进回合数", Mathf.Max(1, turns));
            expectCooperation = EditorGUILayout.Toggle("要求出现部队协作", expectCooperation);
            minCooperationPlans = EditorGUILayout.IntField("最少多部队协作计划", Mathf.Max(1, minCooperationPlans));
            stopEditorOnFinish = EditorGUILayout.Toggle("结束后退出 Play", stopEditorOnFinish);

            EditorGUILayout.Space(8);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("生成测试存档", GUILayout.Height(28)))
                GenerateFromUI(false);
            if (GUILayout.Button("生成 AI 协作用例", GUILayout.Height(28)))
                GenerateFromUI(false);
            if (GUILayout.Button("生成并运行", GUILayout.Height(28)))
                GenerateFromUI(true);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("运行已有计划", GUILayout.Height(24)))
                RunPlan();
            if (GUILayout.Button("停用计划", GUILayout.Height(24)))
                DisablePlanMenu();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(8);
            EditorGUILayout.HelpBox(
                "运行时会自动读档并推进指定回合数；结束后在 Logs/scenario_test_report.json 输出报告。\n"
                + "存档目录：" + SaveDirectory() + "\n计划文件：" + PlanPath(),
                MessageType.Info);

            EditorGUILayout.EndScrollView();
        }

        void GenerateFromUI(bool runAfter)
        {
            if (string.IsNullOrEmpty(sourceSave) || !File.Exists(sourceSave))
            {
                EditorUtility.DisplayDialog("生成失败", "源存档不存在：" + sourceSave, "确定");
                return;
            }

            string error;
            string dataPath;
            string planPath;
            if (!GenerateCase(sourceSave, outputName, clearPlayers, turns, minCooperationPlans,
                stopEditorOnFinish, out dataPath, out planPath, out error, year, month, day, turnCount,
                expectCooperation))
            {
                EditorUtility.DisplayDialog("生成失败", error, "确定");
                return;
            }

            Debug.Log("[剧本测试] 已生成\n存档: " + dataPath + "\n计划: " + planPath);
            if (runAfter)
                RunPlan();
        }

        /// <summary>生成测试存档与测试计划。</summary>
        public static bool GenerateCase(string sourceSave, string outputName, bool clearPlayers,
            int turns, int minCooperationPlans, bool stopEditorOnFinish,
            out string dataPath, out string planPath, out string error,
            int year = -1, int month = -1, int day = -1, int turnCount = -1,
            bool expectCooperation = true)
        {
            dataPath = null;
            planPath = PlanPath();
            error = null;

            if (string.IsNullOrEmpty(outputName))
                outputName = "save_ai_cooperation";

            string saveDir = SaveDirectory();
            System.IO.Directory.CreateDirectory(saveDir);
            dataPath = (saveDir + "/" + outputName + ".json").Replace("\\", "/");

            ScenarioTestSaveOptions options = new ScenarioTestSaveOptions();
            options.name = "AI 部队协作测试";
            options.clearPlayers = clearPlayers;
            options.year = year;
            options.month = month;
            options.day = day;
            options.turnCount = turnCount;

            if (!ScenarioTestDataBuilder.CreateTestSave(sourceSave, dataPath, options, out error))
                return false;

            ScenarioTestPlan plan = ScenarioTestDataBuilder.CreateCooperationPlan(
                dataPath, LogDirectory() + "/scenario_test_report.json", Mathf.Max(1, turns));
            plan.expectCooperation = expectCooperation;
            plan.minMultiTroopPlans = Mathf.Max(1, minCooperationPlans);
            plan.minAssaultPlans = Mathf.Max(1, minCooperationPlans);
            plan.stopEditorOnFinish = stopEditorOnFinish;
            if (!plan.Save(planPath))
            {
                error = "测试计划写入失败：" + planPath;
                return false;
            }

            return true;
        }

        static void RunPlan()
        {
            if (EditorApplication.isPlaying)
            {
                EditorUtility.DisplayDialog("无法运行", "请先停止当前的 Play 模式。", "确定");
                return;
            }

            if (!EditorSceneManager.GetActiveScene().path.Equals(GameScenePath))
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                    return;
                EditorSceneManager.OpenScene(GameScenePath);
            }

            Debug.Log("[剧本测试] 进入 Play 模式，将从计划文件自动开始");
            EditorApplication.isPlaying = true;
        }

        static string RootPath()
        {
            if (!string.IsNullOrEmpty(Sango.Path.SaveRootPath))
                return Sango.Path.SaveRootPath.Replace("\\", "/");

            // 编辑器未初始化游戏路径时，从构建目录配置读取
            string settingFile = Application.dataPath + "/../FrameworkProjectDataDir";
            if (File.Exists(settingFile))
                return File.ReadAllText(settingFile).Trim().Replace("\\", "/");
            return System.IO.Path.GetFullPath(Application.dataPath + "/../../Build").Replace("\\", "/");
        }

        static string SaveDirectory()
        {
            return RootPath() + "/Save";
        }

        static string LogDirectory()
        {
            return RootPath() + "/Logs";
        }

        static string PlanPath()
        {
            return RootPath() + "/Test/scenario_test_plan.json";
        }

        static string DefaultSourceSave()
        {
            string dir = SaveDirectory();
            if (!System.IO.Directory.Exists(dir))
                return "";
            string preferred = (dir + "/auto_save2.json").Replace("\\", "/");
            if (File.Exists(preferred))
                return preferred;
            string[] files = System.IO.Directory.GetFiles(dir, "*.json");
            return files.Length > 0 ? files[0].Replace("\\", "/") : "";
        }
    }
}
