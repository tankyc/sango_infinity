/*
 * 文件名：ScenarioTestOverlay.cs
 * 描述：剧本测试信息浮层（IMGUI）。
 *
 * 不依赖 window_game 预制体，测试模式下自动创建；
 * 显示回合/势力/城池/部队/错误数，并提供单步推进按钮与热键。
 */

using System;
using UnityEngine;

namespace Sango.Core
{
    /// <summary>剧本测试信息浮层。</summary>
    public class ScenarioTestOverlay : MonoBehaviour
    {
        static ScenarioTestOverlay instance;

        float turnStartTime;
        int lastTurn = int.MinValue;
        float lastTurnMs;
        float fps = 60f;

        public static void Ensure()
        {
            if (instance != null)
                return;
            GameObject go = new GameObject("[ScenarioTestOverlay]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            instance = go.AddComponent<ScenarioTestOverlay>();
            RouteDebugOverlay.Ensure();
        }

        public static void Destroy()
        {
            if (instance == null)
                return;
            UnityEngine.Object.Destroy(instance.gameObject);
            instance = null;
            RouteDebugOverlay.DestroyOverlay();
        }

        void Update()
        {
            Scenario s = Scenario.Cur;
            if (s == null)
                return;

            ScenarioTestMode.SetCurrentTurn(s.Info.turnCount);
            fps += ((1f / Mathf.Max(0.0001f, Time.unscaledDeltaTime)) - fps) * 0.1f;

            if (s.Info.turnCount != lastTurn)
            {
                if (lastTurn != int.MinValue)
                {
                    lastTurnMs = (Time.realtimeSinceStartup - turnStartTime) * 1000f;
                    turnStartTime = Time.realtimeSinceStartup;
                }
                else
                {
                    turnStartTime = Time.realtimeSinceStartup;
                }
                lastTurn = s.Info.turnCount;
            }

            HandleHotkeys(s);
        }

        void HandleHotkeys(Scenario s)
        {
            if (Input.GetKeyDown(KeyCode.F8))
            {
                if (s.IsAlive)
                    ScenarioTestMode.Pause();
                else
                    ScenarioTestMode.Resume();
            }
            if (Input.GetKeyDown(KeyCode.F9))
                ScenarioTestMode.NextForce();
            if (Input.GetKeyDown(KeyCode.F10))
                ScenarioTestMode.NextTurn();
        }

        void OnGUI()
        {
            Scenario s = Scenario.Cur;
            if (s == null || !ScenarioTestMode.Enabled)
                return;

            int forceCount = 0;
            int cityCount = 0;
            int troopCount = 0;
            int personCount = 0;

            s.forceSet.ForEach(f => { if (f != null && f.IsAlive) forceCount++; });
            s.citySet.ForEach(c => { if (c != null && c.IsAlive) cityCount++; });
            s.troopsSet.ForEach(t => { if (t != null && t.IsAlive) troopCount++; });
            s.personSet.ForEach(p => { if (p != null && p.IsAlive) personCount++; });

            const float width = 460f;
            GUILayout.BeginArea(new Rect(10, 10, width, 380), GUI.skin.box);

            GUILayout.Label("<b>剧本测试模式</b>", new GUIStyle(GUI.skin.label) { richText = true, fontSize = 16 });
            GUILayout.Label("日期：" + s.GetDateStr() + "    回合：" + s.Info.turnCount);
            string forceName = s.CurRunForce != null ? s.CurRunForce.Name + " (ID " + s.CurRunForce.Id + ")" : "无";
            GUILayout.Label("当前势力：" + forceName + "    状态：" + StateText(s));
            GUILayout.Label("存活：势力 " + forceCount + " / 城 " + cityCount + " / 部队 " + troopCount + " / 武将 " + personCount);
            GUILayout.Label(string.Format("上回合耗时：{0:F0} ms    FPS：{1:F0}", lastTurnMs, fps));
            GUILayout.Label("错误：" + ScenarioTestMode.ErrorCount + "    警告：" + ScenarioTestMode.WarningCount);

            if (ScenarioTestDriver.IsRunning)
                GUILayout.Label(ScenarioTestDriver.ProgressText);

            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            if (s.IsAlive)
            {
                if (GUILayout.Button("暂停 (F8)", GUILayout.Height(28)))
                    ScenarioTestMode.Pause();
            }
            else
            {
                if (GUILayout.Button("继续 (F8)", GUILayout.Height(28)))
                    ScenarioTestMode.Resume();
            }
            if (GUILayout.Button("下一势力 (F9)", GUILayout.Height(28)))
                ScenarioTestMode.NextForce();
            if (GUILayout.Button("下一回合 (F10)", GUILayout.Height(28)))
                ScenarioTestMode.NextTurn();
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("自动推进", GUILayout.Height(24)))
                ScenarioTestMode.ResumeAuto();
            if (GUILayout.Button("单回合", GUILayout.Height(24)))
            {
                ScenarioTestMode.AdvanceMode = ScenarioTestAdvanceMode.StepTurn;
                ScenarioTestMode.NextTurn();
            }
            if (GUILayout.Button("单势力", GUILayout.Height(24)))
            {
                ScenarioTestMode.AdvanceMode = ScenarioTestAdvanceMode.StepForce;
                ScenarioTestMode.NextForce();
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("保存测试档", GUILayout.Height(24)))
                SaveTestSnapshot(s);
            if (GUILayout.Button("关闭测试模式", GUILayout.Height(24)))
                ScenarioTestMode.SetEnabled(false);
            GUILayout.EndHorizontal();

            ScenarioTestLogEntry[] errors = ScenarioTestMode.GetErrors();
            int start = Mathf.Max(0, errors.Length - 3);
            for (int i = start; i < errors.Length; i++)
            {
                string text = errors[i].condition ?? "";
                if (text.Length > 110)
                    text = text.Substring(0, 110) + "...";
                GUILayout.Label("[" + errors[i].time + "] " + text);
            }

            GUILayout.EndArea();
        }

        static string StateText(Scenario s)
        {
            if (ScenarioTestMode.Finished)
                return "已结束";
            if (ScenarioTestMode.IsForceStepBlocked)
                return "等待下一势力";
            if (!s.IsAlive)
                return "已暂停";
            return ScenarioTestMode.AdvanceMode == ScenarioTestAdvanceMode.Auto ? "自动推进" : "单步推进";
        }

        static void SaveTestSnapshot(Scenario s)
        {
            try
            {
                string path = Sango.Path.SaveRootPath + "/Save/test_manual_"
                    + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".json";
                Scenario.WriteSaveSnapshotAsync(s.CreateSaveSnapshot(), path);
                Sango.Log.Warning("[剧本测试] 测试存档已写入：" + path);
            }
            catch (Exception e)
            {
                Sango.Log.Error("[剧本测试] 保存测试存档失败：" + e);
            }
        }
    }
}
