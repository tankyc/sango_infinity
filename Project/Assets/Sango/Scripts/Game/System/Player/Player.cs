using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Sango.Core.Player
{
    [GameSystem]
    public class Player : GameSystem
    {
        public ShortScenario[] all_saved_scenario_list = new ShortScenario[40];
        public ShortScenario[] all_auto_saved_scenario_list = new ShortScenario[10];
        private bool loading;
        private int autoSaveIndex = -1;
        private long autoSaveTime = 0;
        public int autoSave = 0;
        public int autoSaveTurnType = 0;
        int[] autoTurn = new int[] { 2, 3, 4, 6, 10 };
        public int currentTurnCount = 0;

        /// <summary>
        /// 上一次为自动存档计数的回合号，用于"一个大回合只累加一次"。
        /// 初值 -1：任何剧本的回合号都从 0/1 起，不会与它撞车。
        /// </summary>
        int lastCountedTurn = -1;

        public override void Init()
        {
            InitSaveFile();
            InitAutoSaveFile();
            currentTurnCount = 0;
            lastCountedTurn = -1;
            GameEvent.OnForceTurnStart += OnForceTurnStart;
            GameEvent.OnGameSetting += OnGameSetting;
            GameEvent.OnGameSettingApply += OnGameSettingApply;
            autoSave = PlayerPrefs.GetInt("AutoSave", 0);
            autoSaveTurnType = PlayerPrefs.GetInt("AutoSaveTurnType", 0);

        }

        public override void Clear()
        {
            GameEvent.OnForceTurnStart -= OnForceTurnStart;
            GameEvent.OnGameSetting -= OnGameSetting;
            GameEvent.OnGameSettingApply -= OnGameSettingApply;
        }

        /// <summary>
        /// 保存自定义数据
        /// </summary>
        /// <param name="scenario"></param>
        /// <param name="index"></param>
        void OnGameSettingApply()
        {
            PlayerPrefs.SetInt("AutoSave", autoSave);
            PlayerPrefs.SetInt("AutoSaveTurnType", autoSaveTurnType);
            PlayerPrefs.Save();
        }

        void OnGameSetting(IVariablesSetting variablesSetting)
        {
            // 音频设置
            variablesSetting.AddBigTitle("游戏设置");

            variablesSetting.AddToggleItem("自动存档", autoSave == 1,
                (v) =>
                {
                    autoSave = v ? 1 : 0;
                });
            variablesSetting.AddDropdownItem("自动存档间隔回合", autoSaveTurnType,
                new List<string>(new string[]
                {
                    "1回合",
                    "2回合",
                    "3回合",
                    "5回合",
                    "10回合",
                }),
                (index) =>
                {
                    autoSaveTurnType = index;
                });
        }

        /// <summary>
        /// 自动存档计时。
        ///
        /// 为什么仍然挂在"势力回合开始（<see cref="GameEvent.OnForceTurnStart"/>）"而不是"大回合开始"：
        /// <see cref="AutoSave"/> 会把 <see cref="ScenarioInfo.curForceId"/> 一起写进存档，
        /// 新存档另记实际待行动队列。继续在首支势力开始行动后保存，确保回合准备已完成。
        ///
        /// 计时口径改按大回合去重（一个回合只在最先开始行动的势力这里累加一次），于是同时修好两件事：
        ///   · 上帝放置模式（场上没有玩家势力）以前永远不计进度 → 放置几小时也不会自动存档；
        ///   · 同时控制多个玩家势力时以前一个回合被累加多次 → 存档间隔被悄悄缩短。
        /// 单一玩家势力的常规局面下"大回合数 == 玩家回合数"，现有手感不变。
        /// </summary>
        /// <param name="force">本回合开始行动的势力</param>
        /// <param name="scenario">当前剧本</param>
        void OnForceTurnStart(Force force, Scenario scenario)
        {
            if (autoSave != 1 || force == null || scenario == null)
                return;

            // 本大回合已经计过就直接返回：每个回合只会有"第一支开始行动的势力"走到下面的累加
            if (scenario.Info.turnCount == lastCountedTurn)
                return;
            lastCountedTurn = scenario.Info.turnCount;

            currentTurnCount++;
            if (currentTurnCount >= autoTurn[autoSaveTurnType])
            {
                AutoSave();
                currentTurnCount = 0;
            }
        }

        /// <summary>
        /// 跨剧本复位自动存档计时，由 <see cref="ScenarioLifecycle.BeginShutdown"/> 在收尾时调用。
        /// 不一起复位 <see cref="lastCountedTurn"/> 的话，新剧本首个回合可能被上一次开局留下的回合号吞掉。
        /// </summary>
        public void ResetTurnCounters()
        {
            currentTurnCount = 0;
            lastCountedTurn = -1;
        }

        public static string GetSaveFileName(int index)
        {
            return $"{Path.SaveRootPath}/Save/save{index}.json";
        }
        public static string GetAutoSaveFileName(int index)
        {
            return $"{Path.SaveRootPath}/Save/auto_save{index}.json";
        }

        /// <summary>
        /// 读取一个存档槽位的基础信息(只读文件头部的 Info 段,不解析地图/势力)
        /// 存档损坏或缺少基础信息时返回 null,该槽位按"空存档"显示,不会让整个读档界面打不开
        /// </summary>
        /// <param name="fileName">存档文件完整路径</param>
        ShortScenario LoadSaveInfo(string fileName)
        {
            try
            {
                ShortScenario scenario = new ShortScenario(fileName);
                if (scenario.Info == null)
                {
                    Sango.Log.Error($"存档缺少基础信息,已跳过: {fileName}");
                    return null;
                }
                return scenario;
            }
            catch (System.Exception e)
            {
                Sango.Log.Error($"存档读取失败,已跳过: {fileName} {e.Message}");
                return null;
            }
        }

        void InitSaveFile()
        {
            for (int i = 1; i <= all_saved_scenario_list.Length; i++)
            {
                string fileName = GetSaveFileName(i);
                if (File.Exists(fileName))
                {
                    Sango.Log.Info($"Find Saved data : {fileName}");
                    all_saved_scenario_list[i - 1] = LoadSaveInfo(fileName);
                }
            }
        }
        void InitAutoSaveFile()
        {
            for (int i = 1; i <= all_auto_saved_scenario_list.Length; i++)
            {
                string fileName = GetAutoSaveFileName(i);
                if (File.Exists(fileName))
                {
                    Sango.Log.Info($"Find Saved data : {fileName}");
                    ShortScenario scenario = LoadSaveInfo(fileName);
                    if (scenario != null && scenario.Info.dateTime > autoSaveTime)
                    {
                        autoSaveTime = scenario.Info.dateTime;
                        autoSaveIndex = i - 1;
                        if (autoSaveIndex >= all_auto_saved_scenario_list.Length)
                            autoSaveIndex = 0;
                    }
                    all_auto_saved_scenario_list[i - 1] = scenario;
                }
                else
                {
                    if (autoSaveIndex == -1)
                        autoSaveIndex = i - 1;
                }
            }
        }
        /// <summary>
        /// 存档：主线程生成内存快照，磁盘写入放到后台线程。
        ///
        /// 快照生成（序列化）结束后调用方可以立即继续游戏；只有落盘是异步的。
        /// 存档列表项在快照生成后立即更新（它只依赖 Info，不依赖磁盘），
        /// 真正需要文件内容的地方（读档 / 存档详情）会等待后台写入完成。
        /// </summary>
        /// <param name="index">存档槽位下标</param>
        /// <param name="onComplete">落盘完成回调（主线程执行）；true 表示成功。可为 null</param>
        public void Save(int index, System.Action<bool> onComplete = null)
        {
            string fileName = GetSaveFileName(index + 1);

            byte[] snapshot;
            try
            {
                GameEvent.OnGameSave?.Invoke(Scenario.Cur, index, false);
                // 主线程生成内存快照（这里包含耗时的序列化，但不做磁盘 IO）
                snapshot = Scenario.Cur.CreateSaveSnapshot();
            }
            catch (Exception e)
            {
                Sango.Log.Error($"存档生成快照失败：{fileName}\n{e.GetType().Name}: {e.Message}");
                onComplete?.Invoke(false);
                return;
            }

            // 刚生成的快照，其 Info 就是内存里这一份：直接用副本构造，省掉"再打开文件读一遍 Info"的冗余 IO。
            // 正文（势力 / 武将 / 城池）仍由 LoadContent 在需要时惰性读取。
            ShortScenario previous = all_saved_scenario_list[index];
            ShortScenario scenario = ShortScenario.FromInfo(Scenario.Cur.Info.Clone(), fileName);
            all_saved_scenario_list[index] = scenario;

            Task<bool> writeTask = Scenario.WriteSaveSnapshotAsync(snapshot, fileName);
            NotifySaveCompleted(writeTask, ok =>
            {
                // 写盘失败时撤回内存里的槽位，避免界面上出现一个实际不存在的存档
                if (!ok && ReferenceEquals(all_saved_scenario_list[index], scenario))
                    all_saved_scenario_list[index] = previous;
                onComplete?.Invoke(ok);
            });
        }

        /// <summary>
        /// 把后台落盘结果转回主线程回调（Unity API 只能在主线程访问）。
        /// </summary>
        static void NotifySaveCompleted(Task<bool> task, System.Action<bool> onComplete)
        {
            if (App.Instance == null)
                return;
            App.Instance.StartCoroutine(WaitSaveCompleted(task, onComplete));
        }

        static IEnumerator WaitSaveCompleted(Task<bool> task, System.Action<bool> onComplete)
        {
            while (!task.IsCompleted)
                yield return null;

            bool ok = task.Status == TaskStatus.RanToCompletion && task.Result;
            onComplete?.Invoke(ok);
        }

        public void Load(int index)
        {
            LoadFromFile(GetSaveFileName(index + 1));
        }

        /// <summary>按完整路径读档（剧本测试驱动 / 工具使用）。</summary>
        public void LoadFromPath(string fileName)
        {
            LoadFromFile(fileName);
        }

        /// <summary>
        /// 读档统一入口:整条链路都包在保护里。
        /// 模组与存档不一致时,剧本数据很可能在中途对不上而抛异常(数组越界/空引用/配置缺失),
        /// 一旦失败必须回到主菜单并提示玩家,绝不能把人留在"只初始化了一半"的剧本里。
        /// </summary>
        /// <param name="fileName">存档文件完整路径</param>
        void LoadFromFile(string fileName)
        {
            if (loading) return;
            App.Instance.StartCoroutine(LoadFromFileRoutine(fileName));
        }

        IEnumerator LoadFromFileRoutine(string fileName)
        {
            loading = true;
            try
            {
                Task<bool> pending;
                while ((pending = Scenario.PendingSaveFor(fileName)) != null)
                {
                    while (!pending.IsCompleted) yield return null;
                    if (pending.Status != TaskStatus.RanToCompletion || !pending.Result)
                    {
                        GameDialog.Instance.Open(GameDialog.DialogStyle.Normal,
                            "本次存档未写入，已取消读档并保留当前游戏。", null);
                        yield break;
                    }
                }
                yield return StartGameRoutine(fileName);
            }
            finally { loading = false; }
        }

        IEnumerator StartGameRoutine(string fileName)
        {
            Scenario selected;
            try
            {
                GameDialog.Instance.Reset();
                Window.Instance.CloseAll();

                // 【顺序】必须先让旧剧本收尾，再显示 loading。
                // 反过来的话，Quit() → ScenarioLifecycle.BeginShutdown() 里的系统出栈 / 对话复位
                // 会碰到刚打开的 loading 实例：CloseAll 已经让它走了
                // OnCloseAction → PoolManager.Recycle，紧接着 Open 又从池里取回同一个对象，
                // 之后 Scenario.Start 里的 Close("window_loading") 就可能因为实例失效而落空 ——
                // 表现就是"loading 遮罩关不掉，剧本却在跑"。
                Quit();
                selected = new Scenario(fileName);
                Scenario.CurSelected = selected;
                Window.Instance.Open("window_loading");
            }
            catch (System.Exception e)
            {
                OnLoadFailed(fileName, e);
                yield break;
            }

            // 2.等待一帧,确保 loading 界面已经显示成功(渲染到屏幕上)之后,再执行后续逻辑
            yield return null;

            // 3.关闭剧本参数界面
            if (Scenario.CurSelected != selected) yield break;
            try { Window.Instance.Close("window_scenario_variables"); }
            catch (System.Exception e)
            {
                OnLoadFailed(fileName, e);
                yield break;
            }

            // 4.分帧加载剧本:解析通用数据 → 解析剧本数据 → 构建开局势力 → 读取地图数据 → 初始化世界,
            // 加载成功后由 Scenario.Start() 移除 loading 界面并进入游戏
            yield return Scenario.StartScenarioRoutine(selected, null);
        }

        /// <summary>
        /// 读档失败兜底:回主菜单 + 弹提示。
        /// 收尾过程本身也可能因为半成品数据抛异常,所以每一步都单独兜一层,
        /// 保证玩家至少能看到失败原因,而不是卡在 loading 界面。
        /// </summary>
        /// <param name="fileName">出错的存档文件</param>
        /// <param name="e">原始异常</param>
        void OnLoadFailed(string fileName, System.Exception e)
        {
            Sango.Log.Error($"读档失败: {fileName}\n{e.Message}\n{e.StackTrace}");

            try
            {
                Scenario.CurSelected = null;
                QuitToMainMenu();
            }
            catch (System.Exception quitError)
            {
                Sango.Log.Error("读档失败后回主菜单再次出错: " + quitError.Message);
            }

            try
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.Normal,
                    "存档加载失败,可能是因为模组与存档不一致导致的数据缺失。\n"
                    + $"（存档: {System.IO.Path.GetFileName(fileName)}）", null);
            }
            catch (System.Exception dialogError)
            {
                Sango.Log.Error("读档失败提示弹窗打开失败: " + dialogError.Message);
            }
        }

        public void AutoSave()
        {
            string fileName = GetAutoSaveFileName(autoSaveIndex + 1);

            byte[] snapshot;
            try
            {
                GameEvent.OnGameSave?.Invoke(Scenario.Cur, autoSaveIndex, true);
                // 与手动存档一致：主线程出快照，后台写盘，不阻塞回合流程
                snapshot = Scenario.Cur.CreateSaveSnapshot();
            }
            catch (Exception e)
            {
                Sango.Log.Error($"自动存档生成快照失败：{fileName}\n{e.GetType().Name}: {e.Message}");
                return;
            }

            // 同上：用内存 Info 的副本构造存档列表项，避免存完盘又立刻读一遍文件头。
            ShortScenario scenario = ShortScenario.FromInfo(Scenario.Cur.Info.Clone(), fileName);
            int slot = autoSaveIndex;

            Task<bool> writeTask = Scenario.WriteSaveSnapshotAsync(snapshot, fileName);
            NotifySaveCompleted(writeTask, ok =>
            {
                // 只有真正落盘成功才占用槽位，失败不留下"幽灵存档"
                if (ok)
                    all_auto_saved_scenario_list[slot] = scenario;
            });

            autoSaveIndex++;
            if (autoSaveIndex >= all_auto_saved_scenario_list.Length)
                autoSaveIndex = 0;
        }

        public void LoadAutoFile(int index)
        {
            LoadFromFile(GetAutoSaveFileName(index + 1));
        }

        /// <summary>
        /// 关闭当前剧本。读档 / 回主菜单都必须走这里。
        ///
        /// 不要直接调 <see cref="Scenario.OnGameShutdown"/>：那只收剧本自身，
        /// 而表现层事件队列、对话队列、系统栈、AI 参数等常驻对象会留下上一次开局的痕迹，
        /// 第二次开局就会出现幽灵行为（旧事件被续播、订阅叠加、输入点不动…）。
        /// </summary>
        public void Quit()
        {
            ScenarioLifecycle.BeginShutdown();
        }

        public void QuitToMainMenu()
        {
            Quit();
            Window.Instance.CloseAll();
            Window.Instance.DestroyAll();
            Window.Instance.Open("window_start");

        }
    }
}
