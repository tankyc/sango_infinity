/*
 * 文件名：Game.cs
 * 描述：游戏核心类，管理游戏的初始化、更新、暂停、恢复和关闭
 * 创建日期：2026-03-27
 * 最后修改：2026-03-27
 */

using Sango.Core.Action;
using Sango.Loader;
using Sango.Mod;
using Sango.Render;
using Sango.Tools;
using Sango.Manager;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.Core
{
    /// <summary>
    /// 游戏核心类，管理游戏的初始化、更新、暂停、恢复和关闭
    /// </summary>
    public class Game : App
    {
        private static Game _instance;
        public GameLua Lua { get; } = new GameLua();

        public new static Game Instance
        {
            get
            {
                if (_instance == null)
                {
#if UNITY_EDITOR
                    try
                    {
                        _instance = new Game();
                        _app_instance = _instance;
                    }
                    catch (System.Exception e)
                    {
                        UnityEngine.Debug.LogError(e);
                    }
#else
                    _instance = new Game();
                    _app_instance = _instance;
#endif
                }
                return _instance;
            }
        }


        /// <summary>
        /// 初始化状态
        /// </summary>
        bool inited = false;

        /// <summary>
        /// 初始化游戏
        /// </summary>
        /// <param name="start">启动脚本实例</param>
        /// <param name="targetPlatform">目标平台</param>
        public override void Init(MonoBehaviour start, Platform.PlatformName targetPlatform)
        {
            shutdown = false;
            GameMedia.Instance.Init();
            GameSetting.Instance.Initialize();
            inited = false;
            CanvasScalerFactor = CanvasScaler.referenceResolution.y / 1080f;
            base.Init(start, targetPlatform);
#if UNITY_EDITOR || UNITY_STANDALONE || UNITY_ANDROID || UNITY_IOS
            try { Lua.Init(); }
            catch (System.Exception e) { Debug.LogException(e); }
#endif
            Window.Instance.Init(1024, 720);
            ActionBase.Init();
            Condition.Init();
            BuffEffect.Init();
            SkillEffect.Init();
            Trigger.Init();
            PersonFunctions.Init();
            TroopCompareFunction.Init();
            SkillSuccessMethod.Init();
            SkillSpellConditionMethod.Init();
            SkillCriticalMethod.Init();
            SkillRangeFilterMethod.Init();
            // 战斗公式逻辑库（与上面四个同一套可插拔范式）
            TroopDamageMethod.Init();
            GarrisonDamageMethod.Init();
            DurabilityDamageMethod.Init();
            ModManager.Instance.Init();
            GameLanguage.Instance.Init("cn");
            GameSystemManager.Instance.Init();
            GameLogin.Instance.Init();
            GameVersion.Instance.Init();
            StartCoroutine(GameInit());
        }

        private bool shutdown;

        /// <summary>关闭游戏</summary>
        public override void Shutdown()
        {
            if (shutdown) return;
            shutdown = true;
            inited = false;
            SeasonTransition.Cancel();
            //MapRender.Instance.Clear();
            Sango.Log.Info("游戏关闭");

            // 存档是后台落盘的：退出前等排队中的写入完成，避免最后一次存档被进程退出截断
            Sango.Core.Scenario.FlushPendingSaves();

            try { GameEvent.OnGameShutdown?.Invoke(); }
            finally
            {
                try { Lua.Dispose(); }
                finally { Sango.Manager.AudioManager.Instance.Shutdown(); }
            }
        }

        /// <summary>
        /// 暂停游戏
        /// </summary>
        public override void Pause()
        {
            Sango.Log.Info("游戏暂停");
            GameEvent.OnGamePause?.Invoke();
        }

        /// <summary>
        /// 恢复游戏
        /// </summary>
        public override void Resume()
        {
            Sango.Log.Info("游戏恢复");
            GameEvent.OnGameResume?.Invoke();
        }

        /// <summary>
        /// 游戏初始化协程
        /// </summary>
        /// <returns>协程迭代器</returns>
        IEnumerator GameInit()
        {
            //Window.Instance.Open("window_loading");
            //yield return new WaitForSeconds(0.5f);
            yield return null;
            ModManager.Instance.InitMods();

            // Mod 加载完成后启动路线缓存异步预热（等待具体地图/剧本就绪）
            RouteCacheWarmup.Ensure();

#if UNITY_STANDALONE_WIN || UNITY_EDITOR
            CursorManager.Instance.InitCursorTextures();
            CursorManager.Instance.SetCursorStyle(0);
#endif
            // 初始化音效管理器
            SkillVisualizer.Init();

            // 初始化外交管理器
            //DiplomacyManager.Instance.Init();
            //DiplomacyEventManager.Instance.Init();

            GameData.Instance.Init();

            // 安装单挑系统的表现层工厂（卡牌表现 window_duel）
            Duel.DuelIntegration.Install();

            // 安装舌战系统：表现层工厂（window_debate）+ 玩法触发点（外交失败 / 招募失败按概率进入舌战）
            Debate.DebateIntegration.Install();

            GameEvent.OnGameInit?.Invoke();
            GameState.Instance.ChangeState((int)GameState.State.GAME_START_MENU);
            Window.Instance.Open("window_start");
            Window.Instance.Close("window_loading");
            inited = true;

            // 剧本测试：读取开关与自动测试计划（存在计划时自动读档并开始跑批）
            ScenarioTestDriver.InitFromPrefsAndPlan();
            //Scenario scenario = new Scenario();
            //string path = Path.FindFile("Data/Scenario/Scenario.json");
            //scenario.FilePath = path;
            //scenario.CommonData = GameData.Instance.LoadCommonData();
            ////EnterMapEdior();
            //Scenario.Start(scenario);
            ////scenario.Save(Path.ContentRootPath + "/Save/Scenario.xml");
            //Player.Player.Instance.Init();
        }

        /// <summary>
        /// 进入地图编辑器
        /// </summary>
        public void EnterMapEditor()
        {
            Window.Instance.Close("window_start");
            Window.Instance.Close("window_start_project");
            GameObject map = new GameObject("map");
            MapEditor mapEditor = map.AddComponent<MapEditor>();
        }

        /// <summary>
        /// 开始新游戏
        /// </summary>
        public void StartNewGame()
        {
            Window.Instance.Open("window_scenario_select");
            Window.Instance.Close("window_start");
        }

        /// <summary>
        /// 开始游戏
        /// </summary>
        /// <param name="target">场景实例</param>
        public void StartGame(Scenario target)
        {

        }

        /// <summary>
        /// 更新游戏
        /// </summary>
        public override void Update()
        {
            // 驱动资源缓存与资源池的生命周期检查
            // 放在最前面，保证单挑/舌战等独占演出期间以及加载期间也能正常回收资源
            float deltaTime = Time.deltaTime;
            AssetStore.Instance.CheckExpired();
            PoolManager.Instance.CheckExpired(deltaTime);
            Lua.Tick();

            if (!inited) return;

            if (SeasonTransition.Tick())
            {
                GameMedia.Instance.Update();
                return;
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // F7：开发期快速开关剧本测试模式
            if (Input.GetKeyDown(KeyCode.F7))
                ScenarioTestMode.SetEnabled(!ScenarioTestMode.Enabled);
#endif

            // 单挑进行中时独占主循环，暂停剧本推进
            if (Duel.DuelManager.Instance.IsDueling)
            {
                Duel.DuelManager.Instance.Update();
                return;
            }

            // 单挑发起流程在等玩家回答（是否接受 / 是否观看）时，同样暂停剧本推进
            if (Duel.DuelChallengeFlow.IsPending)
            {
                return;
            }

            // 舌战发起流程在等玩家回答（是否观战）时，同样暂停剧本推进
            if (Debate.DebateChallengeFlow.IsPending)
            {
                return;
            }

            // 舌战进行中时独占主循环，暂停剧本推进（带界面时逐帧推进，纯 AI 时一次跑完）
            if (Debate.DebateManager.Instance.IsDebating)
            {
                Debate.DebateManager.Instance.Update();
                return;
            }

            Scenario scenario = Scenario.Cur;
            if (scenario != null)
            {
                GameController.Instance.Update();
                if (Scenario.Cur != scenario) return;

                base.Update();

                // 剧本可能就在上一行的系统更新里被收尾了：
                // 事件系统播完结局界面（window_ending）后会走
                // Player.QuitToMainMenu() → ScenarioLifecycle.BeginShutdown()，
                // 其第 6 步会把 Scenario.Cur 置为 null。
                // 此处若继续往下走，音效 / 回合推进 / Scenario.Cur.useThreadRun
                // 都在作用于一个已经销毁的剧本，会在本方法末尾抛 NullReferenceException。
                if (Scenario.Cur != scenario) return;

                // 更新音效管理器
                GameMedia.Instance.Update();

                GameEvent.OnScenarioTick?.Invoke(scenario, Time.deltaTime);
                if (Scenario.Cur != scenario) return;
                // 控制权交接界面（中途参加 / 委托给AI）打开期间冻结回合推进。
                // 刻意只在 Scenario.Run 这一层拦，而不像上面单挑 / 舌战那样整帧 return：
                // 那两个是独占演出，这里只要求"世界别在我选势力的时候继续跑"，
                // 地图输入与对话框必须照常响应，否则玩家取消不掉界面会被自己锁死。
                // 【必须等世界初始化完成】IsAlive 只在 Scenario.Start() 末尾置 true。
                // 读档 / 开局若在 OnWorldLoaded 中途中断（异常、回调丢失），Cur 已经被赋值，
                // 这里就会开始推进回合 —— 玩家看到的是"loading 没关、地图没铺完，回合却在走"。
                // Scenario.Start() 内部那次 Run() 是直接调用，不受此守卫影响。
                if (Scenario.Cur.IsAlive && !Scenario.Cur.useThreadRun && !ForceControlService.IsTurnBlocked)
                    Scenario.Cur.Run();
            }
        }

        /// <summary>
        /// 调试AI
        /// </summary>
        public static void DebugAI()
        {
            GameAIDebug.Enabled = !GameAIDebug.Enabled;
        }

    }
}
