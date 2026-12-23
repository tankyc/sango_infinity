/*
 * 文件名：ScenarioEventManager.cs
 * 描述：剧本事件调度器——负责事件的触发判定、定时队列推进、运行时状态的读写
 * 创建日期：2026-09-25
 * 最后修改：2026-09-26
 */

using System.Collections.Generic;

namespace Sango.Core.Event
{
    /// <summary>
    /// 剧本事件调度器。
    ///
    /// 职责边界：
    ///   · 本类只回答"**要不要发生、什么时候发生、谁参与**"，不做演出（演出交给 EventRunner）。
    ///   · 事件的驱动一律**订阅 GameEvent 的既有 hook**，不新增游戏主循环。
    ///
    /// 【订阅策略 · 重要】本类是应用级单例（由 GameSystemManager.Init 反射创建），
    /// 在 Init() 里订阅 GameEvent 并**终身不解绑**。
    /// 这样它会被 GameEventBaseline 的基线快照覆盖，读档收尾时不会被误清；
    /// Clear() 只负责清"数据"（队列、计数、缓存），不碰订阅。
    ///
    /// 【读档生命周期】本类的数据清理挂在 ScenarioLifecycle.BeginShutdown() 的 5.5 步，
    /// 见 Game/System/ScenarioLifecycle.cs。
    /// </summary>
    [GameSystem(order = 900)]
    public class ScenarioEventManager : GameSystem
    {
        /// <summary>
        /// 全局旗标 / 全局变量使用的伪事件 Id。
        ///
        /// 为什么复用 EventRunState 而不给 Scenario 加新字段：
        /// 全局旗标（如 "SwornBrothersDone"）需要跨事件读取且进存档，
        /// 而 EventRunState 已经是"随剧本持久化的键值袋"，
        /// 用一个保留 Id 承载它，可零新字段、零新增序列化路径。
        /// </summary>
        public const int GlobalStateEventId = 0;

        /// <summary>
        /// 单例访问入口。
        /// 本类是 [GameSystem]，实例由 GameSystemManager 反射创建并注册，
        /// 因此不能用 Singleton&lt;T&gt;，必须走系统表。
        /// </summary>
        public static ScenarioEventManager Instance
        {
            get { return GameSystem.GetSystem<ScenarioEventManager>(); }
        }

        /// <summary>是否已完成初始化（防止 Game.Init 多次调用造成重复订阅）</summary>
        bool inited;

        /// <summary>事件库（三源加载 + 按触发时机的索引）</summary>
        readonly EventDatabase database = new EventDatabase();

        /// <summary>事件库（只读访问，供调试面板与编辑器查看）</summary>
        public EventDatabase Database { get { return database; } }

        /// <summary>剧本开局年份。用于 ScenarioFilter 的 YearRange 过滤（Info.year 会随游戏推进变化）</summary>
        int scenarioStartYear;

        /// <summary>本回合已求值的事件数（用于 MaxEventEvalPerTurn 预算控制）</summary>
        int evaluatedThisTurn;

        /// <summary>本回合已播放的事件数（用于 MaxEventFirePerTurn 密度控制）</summary>
        int firedThisTurn;

        /// <summary>当前正在播放的事件 Id，0 表示空闲</summary>
        int runningEventId;
        Force pendingWorldUnified;

        /// <summary>
        /// 每回合求值预算上限。防止"数百个事件 × 每回合多次 hook"把帧率吃穿。
        /// 超预算后丢弃普通候选，统一天下不依赖下一回合。
        /// </summary>
        const int MaxEventEvalPerTurn = 200;

        /// <summary>
        /// 每回合最多播放的事件数（密度控制）。
        /// Critical 级事件不受此限——历史节点必须发生。
        /// </summary>
        const int MaxEventFirePerTurn = 3;

        /// <summary>
        /// 【临时硬开关】是否整体停用剧本事件（剧情）。
        ///
        /// 【为什么写死】事件系统在回合开始时会同步求值全部候选并同步播放，
        /// Profiler 实测 <c>Scenario.OnTurnStart</c> 单帧 4123ms / GC 57.1MB，
        /// 其中 <c>EvaluateKind</c> 占 3632ms / 50.4MB —— 已严重到阻塞正常回合流程。
        /// 在根治（条件预编译 + 指令流时间预算）完成并验证前，先整体关掉。
        ///
        /// 【关掉的范围】所有触发时机的自动求值、定时事件队列、强制触发，
        /// **一场都不播**，包括 <see cref="EventDefinition.AlwaysEnabled"/> 的固定事件
        /// （结局 / 统一天下等），因为它们同样经过 <see cref="PlayEvent"/>。
        ///
        /// 【不影响的东西】事件库照常加载、<c>runningEventId</c> 保持 0、
        /// <c>IsPlaying</c> 恒为 false —— 因此不会卡住回合推进与存档。
        ///
        /// 【怎么恢复】把下面这行改成 false 即可，不需要改动任何其他代码。
        /// </summary>
        const bool DisableScenarioEvents = false;

        // 存档仍使用 Scenario.EventStates，索引只记录当前列表中首次出现的位置。
        readonly Dictionary<int, int> statePositions = new Dictionary<int, int>();
        List<EventRunState> indexedStates;
        int indexedCount;
        bool reportedBudgetLimit;

        #region 让路与暂缓

        // 单实体通知直接传引用，免去每格移动的临时数组。暂缓时一并保留格子与工作结果。
        readonly struct TriggerArgs
        {
            public readonly EventTriggerKind kind;
            public readonly SangoObject entity;
            public readonly SangoObject second;
            public readonly SangoObject[] entities;
            public readonly Cell cell;
            public readonly int jobResult;

            public TriggerArgs(EventTriggerKind kind, SangoObject entity, SangoObject second = null,
                Cell cell = null, int jobResult = int.MinValue, SangoObject[] entities = null)
            {
                this.kind = kind;
                this.entity = entities != null && entities.Length > 0 ? entities[0] : entity;
                this.second = second;
                this.cell = cell;
                this.jobResult = jobResult;
                this.entities = entities;
            }

            public List<SangoObject> CopyEntities()
            {
                if (entities != null) return new List<SangoObject>(entities);
                if (second != null) return new List<SangoObject>(2) { entity, second };
                return entity != null ? new List<SangoObject>(1) { entity } : null;
            }
        }

        /// <summary>暂缓上限。旧演出迟迟不结束时不无限堆积，超了明确报错并丢弃。</summary>
        const int MaxDeferredTriggers = 32;

        /// <summary>
        /// 本回合新增的暂缓项数。
        /// 只计数不逐条打日志：TroopLeaveCell 按格触发，AI 大军行军一回合几十上百次，
        /// 逐条输出会把控制台刷爆（见 <see cref="ReportDeferredStats"/>）。
        /// </summary>
        int deferredAddCount;

        /// <summary>本回合因队列满被丢弃的触发数，与 <see cref="deferredAddCount"/> 一起在回合开始时汇总</summary>
        int deferredDropCount;

        /// <summary>暂缓队列（下一回合开始时重试）</summary>
        List<TriggerArgs> deferredTriggers = new List<TriggerArgs>();

        /// <summary>排空暂缓队列时的快照缓冲（复用，避免每次分配）</summary>
        List<TriggerArgs> deferBuffer = new List<TriggerArgs>();

        /// <summary>排空重入锁。排空过程中又产生新的暂缓项时，本轮不再处理，留到下一回合。</summary>
        bool drainingDeferred;

        /// <summary>当前暂缓中的触发数（调试面板用）</summary>
        public int DeferredCount { get { return deferredTriggers.Count; } }

        #endregion

        /// <summary>本回合已求值的事件数（调试面板用）</summary>
        public int EvaluatedThisTurn { get { return evaluatedThisTurn; } }

        /// <summary>本回合已播放的事件数（调试面板用）</summary>
        public int FiredThisTurn { get { return firedThisTurn; } }

        /// <summary>当前是否正在播放事件（播放期间必须阻塞回合推进与存档）</summary>
        public bool IsPlaying { get { return runningEventId > 0; } }

        /// <summary>
        /// 是否正在播放事件（静态便捷判断）。
        ///
        /// 供 <c>Scenario.Run()</c> 这类外部调用点使用 —— 它和旧体系的 RenderEvent 一样，
        /// 需要"演出期间挡住整条回合推进"，否则事件在等玩家点对话框时，
        /// AI 势力会在后台把整个回合跑完。
        /// </summary>
        public static bool IsPlayingNow
        {
            get
            {
                ScenarioEventManager manager = Instance;
                return manager != null && manager.IsPlaying;
            }
        }

        /// <summary>上一次已知的总开关状态，仅用于"开关变化时"打一条日志（避免每帧刷屏）</summary>
        bool lastEnabledState = true;

        /// <summary>
        /// 剧本事件系统总开关（剧本参数：<see cref="ScenarioVariables.eventSystemEnabled"/>）。
        ///
        /// 只管控**常规剧本事件**：关掉后常规事件不再触发、定时队列不推进、暂缓项不重试。
        ///
        /// **固定游戏事件**（<see cref="EventDefinition.AlwaysEnabled"/>）是例外：
        /// 它们承担"游戏流程完整性"（结局演出、退出出口），无论开关如何都照常触发。
        /// 因此本属性为 false **不等于**"事件系统完全停摆"。
        ///
        /// 另外：**正在播的那一个事件会播完**（中途掐断会留下半开窗口）。
        /// 详见 <see cref="ScenarioVariables.eventSystemEnabled"/> 的注释。
        ///
        /// 剧本未加载 / 变量缺失时按"启用"处理：宁可多播，也不要因为数据缺失让整个系统静默失效。
        /// </summary>
        public bool Enabled
        {
            get
            {
                Scenario scenario = Scenario.Cur;
                bool enabled = scenario == null || scenario.Variables == null
                    ? true
                    : scenario.Variables.eventSystemEnabled;

                // 在 getter 里打日志有点非常规，但这里只在**状态真的变化**时才写一条，
                // 而开关变化正是排查"事件怎么突然不弹了"时最需要的那条线索。
                if (enabled != lastEnabledState)
                {
                    lastEnabledState = enabled;
                    Log.Info(enabled
                        ? "剧本事件系统：已启用"
                        : "剧本事件系统：已关闭（常规剧本事件不再触发、定时队列暂停；固定游戏事件仍会触发，正在播的事件会播完）");
                }

                return enabled;
            }
        }

        /// <summary>当前正在播放的事件 Id，空闲时为 0</summary>
        public int RunningEventId { get { return runningEventId; } }

        /// <summary>剧本开局年份（调试面板用）</summary>
        public int ScenarioStartYear { get { return scenarioStartYear; } }

        #region 生命周期

        /// <summary>
        /// 初始化。由 GameSystemManager.Init() 在 Game.Init() 阶段反射调用一次。
        /// 这里订阅 GameEvent 属于"应用级订阅"，由 GameEventBaseline 保住，终身不解绑。
        /// </summary>
        public override void Init()
        {
            // 防重入：Game.Init 若被再次调用，接口会重复订阅（GameEventBaseline 只兜底、不阻止）
            if (inited) return;
            inited = true;

            Name = "ScenarioEventManager";

            // 注册事件专用的条件与效果。
            // 时机：本方法由 GameSystemManager.Init() 调用（Game.cs:83），
            // 而 Condition.Init() 更早（Game.cs:71），因此核心条件先注册、事件条件后追加，
            // 二者不会互相覆盖；且都早于任何剧本加载，使用前注册表一定是完整的。
            EventConditionFactory.InitAll();
            EventEffectBase.InitAll();

            // 事件库是应用级静态数据，只加载一次（三源合并，Mod 覆盖内置）
            database.Load();

            // —— 回合开始：推进定时队列 + 评估本回合候选事件 ——
            // 注意：Scenario.TurnStart() 是先让各对象跑 OnTurnStart，最后才广播 GameEvent.OnTurnStart，
            // 因此在这里处理时，所有系统都已完成本回合初始化，无需再等一帧。
            GameEvent.OnTurnStart += OnTurnStart;

            // —— 势力回合开始：给 ForceTurnStart 类事件用 ——
            GameEvent.OnForceTurnStart += OnForceTurnStart;

            // —— 剧本开始：清掉上一局的残留缓存，并捕获开局年份 ——
            GameEvent.OnScenarioStart += OnScenarioStart;

            // —— 读档：同上，缓存不能跨局存活 ——
            GameEvent.OnGameLoad += OnGameLoad;

            // —— 城池陷落：CityFall 类事件 ——
            GameEvent.OnCityFall += OnCityFall;

            // —— 武将工作完成：JobFinished 类事件 ——
            // 注意这是**通用**信号，无结果码，且在旧演出执行期间抛出；能用 JobSettled 就别用它。
            GameEvent.OnPersonActionOver += OnPersonActionOver;

            // —— 探索人才结算完成：JobSettled 类事件（带结果码，旧演出结束后才抛）——
            GameEvent.OnCityJobSearchingSettled += OnCityJobSearchingSettled;

            // —— 部队进入格子：TroopEnterCell 类事件（三英战吕布）——
            GameEvent.OnTroopEnterCell += OnTroopEnterCell;
            GameEvent.OnTroopLeaveCell += OnTroopLeaveCell;

            // —— 武将沦为俘虏 / 被处决 / 逃脱：用于人事类事件 ——
            GameEvent.OnPersonCaptured += OnPersonCaptured;
            GameEvent.OnPersonExecute += OnPersonExecute;
            GameEvent.OnPersonEscape += OnPersonEscape;

            // —— 武将归属变化：PersonJoinForce 类事件 ——
            GameEvent.OnPersonChangeBelongCity += OnPersonChangeBelongCity;

            // —— 势力灭亡 ——
            GameEvent.OnForceFall += OnForceFall;

            // —— 统一天下（天下一统）：剧本终局事件（胜利结局）——
            GameEvent.OnWorldUnified += OnWorldUnified;

            // —— 部队创建 / 消灭 ——
            GameEvent.OnTroopCreated += OnTroopCreated;
            GameEvent.OnTroopDestroyed += OnTroopDestroyed;

            // —— 时间推进 ——
            // 注意 DateReach 挂的是 OnDayUpdate（每天一次）。看起来高频，但 EvaluateKind
            // 的第一件事就是取 Kind 索引，索引为空时立刻返回，几乎没有开销；
            // 只有真的写了 DateReach 事件时才会进入条件求值。
            GameEvent.OnDayUpdate += OnDayUpdate;
            GameEvent.OnMonthStart += OnMonthStart;
            GameEvent.OnSeasonUpdate += OnSeasonUpdate;
            GameEvent.OnYearUpdate += OnYearUpdate;
            GameEvent.OnTurnEnd += OnTurnEnd;

            // —— 单挑 / 舌战结束 ——
            GameEvent.OnDuelEnd += OnDuelEnd;
            GameEvent.OnDebateEnd += OnDebateEnd;

            // —— 外交 ——
            GameEvent.OnDiplomacyAlliance += OnDiplomacyAlliance;
            GameEvent.OnDiplomacyTruce += OnDiplomacyTruce;
            GameEvent.OnDiplomacyDeclareWar += OnDiplomacyDeclareWar;
            GameEvent.OnDiplomacySendGift += OnDiplomacySendGift;
            GameEvent.OnDiplomacyMarriage += OnDiplomacyMarriage;

            // ================================================================
            // 第二批订阅（对应 EventTriggerKind 31~67）。
            //
            // 【为什么整批放在 Init 里】GameEvent 的订阅属于"应用级订阅"，
            // 由 GameEventBaseline 兜底、终身不解绑（见类注释），因此这里只增不减。
            // 新增触发时机时，只需要在此加一行订阅 + 下方区域加一个三行回调。
            // ================================================================

            // —— 回合节奏（势力 / 城市 / 部队） ——
            GameEvent.OnForceTurnEnd += OnForceTurnEnd;
            GameEvent.OnPlayerEndTurn += OnPlayerEndTurn;
            GameEvent.OnCityTurnStart += OnCityTurnStart;
            GameEvent.OnCityMonthStart += OnCityMonthStart;
            GameEvent.OnCitySeasonStart += OnCitySeasonStart;
            GameEvent.OnTroopTurnStart += OnTroopTurnStart;
            GameEvent.OnTroopActionOver += OnTroopActionOver;
            GameEvent.OnTroopClear += OnTroopClear;

            // —— 军团 ——
            GameEvent.OnCorpsCreate += OnCorpsCreate;
            GameEvent.OnCorpsDelete += OnCorpsDelete;

            // —— 势力成长 ——
            GameEvent.OnForceResearchComplete += OnForceResearchComplete;
            GameEvent.OnForceChangeCounsellor += OnForceChangeCounsellor;

            // —— 建筑（补齐：BuildingComplete 早已在枚举里定义，此前一直漏订阅，属于死枚举） ——
            GameEvent.OnBuildingComplete += OnBuildingComplete;
            GameEvent.OnBuildingUpgradeComplete += OnBuildingUpgradeComplete;

            // —— 武将成长 / 人事 ——
            GameEvent.OnPersonLevelUp += OnPersonLevelUp;
            GameEvent.OnPersonInjury += OnPersonInjury;
            GameEvent.OnPersonRelease += OnPersonRelease;
            GameEvent.OnPersonChangCurrentCity += OnPersonChangCurrentCity;
            GameEvent.OnPersonUpgradeOfficial += OnPersonUpgradeOfficial;

            // —— 战场 ——
            GameEvent.OnTroopChangeForce += OnTroopChangeForce;
            GameEvent.OnDiscoverEnemyTroop += OnDiscoverEnemyTroop;
            GameEvent.OnFireAdd += OnFireAdd;
            GameEvent.OnSkillActionEnd += OnSkillActionEnd;
            GameEvent.OnDuelStart += OnDuelStart;
            GameEvent.OnDuelChallengeRequest += OnDuelChallengeRequest;
            GameEvent.OnDebateStart += OnDebateStart;
            GameEvent.OnDebateChallengeRequest += OnDebateChallengeRequest;

            // 单挑结算：枚举注释写的是 OnDuelFinished，此前只订阅了 OnDuelEnd。
            // 两个 hook 的时序不同（一个是"演出结束"，一个是"结算完成"），
            // 因此两个都订上：先到的那个赢，后到的会被 EvaluateKind 的 IsPlaying 挡掉，
            // 不会重复播放；若前一个条件不满足，后一个仍有机会，避免漏触发。
            GameEvent.OnDuelFinished += OnDuelFinished;

            // —— 城市工作 / 收获 ——
            GameEvent.OnCityJobResult += OnCityJobResult;
            GameEvent.OnCityJobCounterResult += OnCityJobCounterResult;
            GameEvent.OnCityGainGoldHarvest += OnCityGainGoldHarvest;
            GameEvent.OnCityGainFoodHarvest += OnCityGainFoodHarvest;

            // —— 外交细分 ——
            GameEvent.OnDiplomacyBreakAlliance += OnDiplomacyBreakAlliance;
            GameEvent.OnDiplomacyAllianceRequest += OnDiplomacyAllianceRequest;
            GameEvent.OnDiplomacyTruceRequest += OnDiplomacyTruceRequest;
            GameEvent.OnDiplomacyRequestTechnique += OnDiplomacyRequestTechnique;
            GameEvent.OnDiplomacyRequestTroops += OnDiplomacyRequestTroops;
            GameEvent.OnDiplomacyTrade += OnDiplomacyTrade;
            GameEvent.OnDiplomacyRansom += OnDiplomacyRansom;

            Log.Info("剧本事件系统初始化完成");
        }

        /// <summary>
        /// 清理运行期数据（不解除 GameEvent 订阅，理由见类注释）。
        /// 调用点：ScenarioLifecycle.BeginShutdown() 的 5.5 步。
        /// </summary>
        public override void Clear()
        {
            evaluatedThisTurn = 0;
            firedThisTurn = 0;
            runningEventId = 0;
            scenarioStartYear = 0;
            InvalidateStateIndex();
            reportedBudgetLimit = false;
            ClearDeferredTriggers();
            lastEnabledState = true;    // 换局后重新按"启用"起算，开关变化时才会再打一次日志

            // 正在播放的事件必须一并收尾：档已经没了，它的对话框/选择肢回调都失效了
            EventRunner runner = EventRunner.Instance;
            if (runner != null) runner.Clear();

            // 定时队列挂在 Scenario 上，剧本对象被替换时自然失效；
            // 但如果同一个 Scenario 被反复读档复用，这里要显式清掉，避免"旧待办在新局里冒出来"。
            Scenario scenario = Scenario.Cur;
            if (scenario != null && scenario.ScheduledEvents != null)
            {
                int count = scenario.ScheduledEvents.Count;
                scenario.ScheduledEvents.Clear();
                if (count > 0)
                    Log.Info($"剧本事件系统清理：丢弃 {count} 项定时待办");
            }

            Log.Info("剧本事件系统已清理");
        }

        /// <summary>清空暂缓队列（换局 / 读档时用；注意**不要**在每回合清，那正是要重试它们的时候）</summary>
        void ClearDeferredTriggers()
        {
            deferredTriggers.Clear();
            deferBuffer.Clear();
            drainingDeferred = false;
            ClearPendingWorldUnified();

            // 换局 / 读档时统计也要归零，否则上一局的丢弃数会算到新局头上
            deferredAddCount = 0;
            deferredDropCount = 0;
        }

        void OnScenarioStart(Scenario scenario)
        {
            OnGameLoad(scenario);
            // 读档也会广播 OnScenarioStart，不重复执行新局开场。
            if (scenario?.Info?.isSave != true)
                EvaluateKind(EventTriggerKind.ScenarioStart, null);
        }

        void OnGameLoad(Scenario scenario)
        {
            ResetTurnCounters();
            ClearDeferredTriggers();
            InvalidateStateIndex();
            CaptureStartYear(scenario);
        }

        /// <summary>复位每回合计数器</summary>
        void ResetTurnCounters()
        {
            evaluatedThisTurn = 0;
            reportedBudgetLimit = false;
            firedThisTurn = 0;
            runningEventId = 0;
        }

        /// <summary>新局和读档都使用原始开局年，兼容缺少该字段的旧档。</summary>
        /// <param name="scenario">剧本</param>
        void CaptureStartYear(Scenario scenario)
        {
            ScenarioInfo info = scenario?.Info;
            scenarioStartYear = info == null ? 0 : (info.startYear > 0 ? info.startYear : info.year);
            Log.Info($"剧本事件系统：开局年份 {scenarioStartYear}");
        }

        #endregion

        #region GameEvent hook 入口

        void OnTurnStart(Scenario scenario)
        {
            // 先把上一回合的暂缓 / 丢弃情况汇总成一条日志（每回合最多一条），再复位计数。
            // 必须排在 DrainDeferred 之前：那份统计属于"上一回合"，本轮重试的结果要算到下一回合。
            ReportDeferredStats();
            ResetTurnCounters();

            // 总开关关掉时：不推进定时队列、不重试暂缓项。
            // 定时队列里的待办项**保留**（不丢），重新打开后按回合逐条补播。
            //
            // 但**不能在这里早返回** —— 第三步的 EvaluateKind 会按事件自身的
            // AlwaysEnabled 过滤，让"固定游戏事件"（统一天下等结局事件）在开关关闭后照常触发。
            // 早返回会把这些事件一起静默掉，恰好抹掉了这条分类存在的意义。
            // 【临时硬关】DisableScenarioEvents = true 时不再推进定时队列、不重试暂缓项。
            // 队列内容保留（不丢），开关恢复后按回合逐条补播。
            // 注意：**不能在本方法开头直接 return**，否则 ResetTurnCounters 不执行，
            // runningEventId 可能停留在非 0 值上，导致 IsPlaying 恒为 true 卡死回合推进。
            if (Enabled && !DisableScenarioEvents)
            {
                // 第一步：推进定时队列（跨回合事件链在此接上）
                ProcessScheduledQueue(scenario);

                // 第二步：重试上一回合因"演出占用"而暂缓的触发。
                // 放在这里是因为回合开始时上一回合的所有演出（含 AI 行军）都已结束，是天然的安静点。
                DrainDeferred();
            }

            // 第三步：评估本回合的常驻时机事件（常规事件由 EvaluateKind 内部按开关过滤）
            EvaluateKind(EventTriggerKind.TurnStart, null);
            EvaluateKind(EventTriggerKind.DateReach, null);
        }

        void OnForceTurnStart(Force force, Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.ForceTurnStart, force);
        }

        void OnCityFall(City city, Force force, Troop troop)
        {
            EvaluateKind(EventTriggerKind.CityFall, city);
        }

        void OnPersonActionOver(Person person)
        {
            EvaluateKind(EventTriggerKind.JobFinished, person);
        }

        void OnTroopEnterCell(Troop troop, Cell destination, Cell previous)
        {
            // UpdateCell 在写回 troop.cell 前通知。暂缓到下回合的触发也要保留本次目的格。
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.TroopEnterCell, troop, cell: destination));
        }

        void OnPersonCaptured(Person person, Troop captor)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.PersonCaptured, person, captor));
        }

        /// <summary>
        /// 探索人才结算完成（旧演出结束后才抛，带结果码）。
        /// </summary>
        /// <param name="person">执行者</param>
        /// <param name="city">所在城市</param>
        /// <param name="result">结果码：0=发现人才 / &gt;0=发现资金 / -1=一无所获</param>
        /// <param name="found">发现的武将（结果码为 0 时有效）</param>
        void OnCityJobSearchingSettled(Person person, City city, int result, Person found)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.JobSettled, person, city, jobResult: result));
        }

        void OnPersonExecute(Person person, Force force)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.PersonExecute, person, force));
        }

        void OnPersonEscape(Person person, SangoObject captor)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.PersonEscape, person, captor));
        }

        void OnPersonChangeBelongCity(Person person, City from, City to)
        {
            EvaluateKind(EventTriggerKind.PersonJoinForce, person);

            // 同一个 hook 兼作"武将登场"：登场的定义是"武将首次有了所在城市"，
            // 在此之前 from 为 null（未登场 / 在野且无归属）。
            // 引擎没有独立的 OnPersonAppear，这里是唯一能观察到这次状态迁移的公共信号，
            // 因此靠 from == null 做一次判别 —— 早先 PersonAppear 枚举一直没人调用，属于死枚举。
            if (from == null && to != null)
                EvaluateKind(EventTriggerKind.PersonAppear, person);
        }

        void OnForceFall(Force force, City city, Troop troop)
        {
            EvaluateKind(EventTriggerKind.ForceFall, force);
        }

        // 终局可能在其他事件的效果中产生。等它退栈后再播，不能依赖下一回合。
        void OnWorldUnified(Force force)
        {
            if (force == null || DisableScenarioEvents) return;
            if (IsPlaying)
            {
                if (pendingWorldUnified == null)
                    GameEvent.OnScenarioTick += RetryWorldUnified;
                pendingWorldUnified = force;
                return;
            }

            ClearPendingWorldUnified();
            EvaluateKind(EventTriggerKind.WorldUnified, force, true);
        }

        void RetryWorldUnified(Scenario scenario, float elapsed)
        {
            if (IsPlaying) return;
            Force force = pendingWorldUnified;
            ClearPendingWorldUnified();
            if (force != null && scenario == Scenario.Cur)
                EvaluateKind(EventTriggerKind.WorldUnified, force, true);
        }

        void ClearPendingWorldUnified()
        {
            if (pendingWorldUnified == null) return;
            pendingWorldUnified = null;
            GameEvent.OnScenarioTick -= RetryWorldUnified;
        }

        void OnTroopCreated(Troop troop, Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.TroopCreated, troop);
        }

        void OnTroopDestroyed(Troop troop, SangoObject killer, AttackBackInfo atkBack, Scenario scenario)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.TroopDestroyed, troop, killer));
        }

        void OnTroopLeaveCell(Troop troop, Cell from, Cell to)
        {
            EvaluateKind(EventTriggerKind.TroopLeaveCell, troop);
        }

        void OnDayUpdate(Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.DateReach, null);
        }

        void OnMonthStart(Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.MonthStart, null);
        }

        void OnSeasonUpdate(Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.SeasonStart, null);
        }

        void OnYearUpdate(Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.YearStart, null);
        }

        void OnTurnEnd(Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.TurnEnd, null);
        }

        // 单挑 / 舌战的结论实体类型藏在 Duel / Debate 子系统里，
        // 事件侧目前只需要"知道发生了"，参与方由事件自己的槽位声明决定，因此不注入实体。
        void OnDuelEnd(Sango.Core.Duel.Duel duel)
        {
            EvaluateKind(EventTriggerKind.DuelFinished, null);
        }

        void OnDebateEnd(Sango.Core.Debate.Debate debate)
        {
            EvaluateKind(EventTriggerKind.DebateEnd, null);
        }

        void OnDiplomacyAlliance(Force a, Force b, bool success)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DiplomacyAlliance, a, b));
        }

        void OnDiplomacyTruce(Force a, Force b, bool success)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DiplomacyTruce, a, b));
        }

        void OnDiplomacyDeclareWar(Force a, Force b, bool success)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DiplomacyDeclareWar, a, b));
        }

        void OnDiplomacySendGift(Force a, Force b, int amount, bool success)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DiplomacySendGift, a, b));
        }

        void OnDiplomacyMarriage(Force a, Force b, bool success)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DiplomacyMarriage, a, b));
        }

        // 多参与方通知保持第一个实体不变，后续槽位按参数顺序读取。

        void OnForceTurnEnd(Force force, Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.ForceTurnEnd, force);
        }

        void OnPlayerEndTurn(Force force, Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.PlayerEndTurn, force);
        }

        void OnCityTurnStart(City city, Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.CityTurnStart, city);
        }

        void OnCityMonthStart(City city, Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.CityMonthStart, city);
        }

        void OnCitySeasonStart(City city, Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.CitySeasonStart, city);
        }

        void OnTroopTurnStart(Troop troop, Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.TroopTurnStart, troop);
        }

        /// <summary>部队行动结束：注入部队，供"行军途中"类事件判断</summary>
        /// <param name="troop">行动结束的部队</param>
        void OnTroopActionOver(Troop troop)
        {
            EvaluateKind(EventTriggerKind.TroopActionOver, troop);
        }

        void OnTroopClear(Troop troop, Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.TroopClear, troop);
        }

        /// <summary>
        /// 部队易主：注入部队本体（新旧势力在 hook 参数里，事件侧用条件读当前归属即可，
        /// 因为调用此回调时归属已经改完，oldForce 参数只对"变化量"有意义）。
        /// </summary>
        /// <param name="troop">易主的部队</param>
        /// <param name="oldForce">原势力</param>
        /// <param name="newForce">新势力</param>
        void OnTroopChangeForce(Troop troop, Force oldForce, Force newForce)
        {
            EvaluateKind(EventTriggerKind.TroopChangeForce, troop);
        }

        void OnCorpsCreate(Corps corps, Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.CorpsCreated, corps);
        }

        void OnCorpsDelete(Corps corps, Scenario scenario)
        {
            EvaluateKind(EventTriggerKind.CorpsDeleted, corps);
        }

        void OnForceResearchComplete(Force force, Technique technique)
        {
            EvaluateKind(EventTriggerKind.ForceResearchComplete, force);
        }

        void OnForceChangeCounsellor(Force force, Person person)
        {
            EvaluateKind(EventTriggerKind.ForceChangeCounsellor, force);
        }

        /// <summary>建筑完工：注入建筑（合流时 building 必然非空）</summary>
        /// <param name="building">完工的建筑</param>
        /// <param name="workers">参与建造的武将</param>
        void OnBuildingComplete(Building building, SangoObjectList<Person> workers)
        {
            EvaluateKind(EventTriggerKind.BuildingComplete, building);
        }

        void OnBuildingUpgradeComplete(Building building, SangoObjectList<Person> workers)
        {
            EvaluateKind(EventTriggerKind.BuildingUpgradeComplete, building);
        }

        void OnPersonLevelUp(Person person)
        {
            EvaluateKind(EventTriggerKind.PersonLevelUp, person);
        }

        void OnPersonInjury(Person person, Troop troop)
        {
            EvaluateKind(EventTriggerKind.PersonInjury, person);
        }

        void OnPersonRelease(Person person, Force force)
        {
            EvaluateKind(EventTriggerKind.PersonRelease, person);
        }

        void OnPersonChangCurrentCity(Person person, City from, City to)
        {
            EvaluateKind(EventTriggerKind.PersonChangeCurrentCity, person);
        }

        void OnPersonUpgradeOfficial(Person person, Official official)
        {
            EvaluateKind(EventTriggerKind.PersonUpgradeOfficial, person);
        }

        void OnDiscoverEnemyTroop(Force force, City city, Troop troop, Person person)
        {
            EvaluateKind(EventTriggerKind.DiscoverEnemyTroop, force);
        }

        // 战法点火和事件点火都注入起火格。事件直接点火时没有战法实例。
        void OnFireAdd(SkillInstance skill, Fire fire)
        {
            Troop source = skill?.master ?? fire?.srcCell?.troop;
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.FireAdd, source, skill, fire?.cell));
        }

        void OnSkillActionEnd(SkillInstance skill, Cell cell, Troop troop, BuildingBase building)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.SkillActionEnd, troop, building, cell));
        }

        void OnDuelStart(Troop a, Troop b)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DuelStart, a, b));
        }

        void OnDuelChallengeRequest(Troop a, Troop b)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DuelChallenge, a, b));
        }

        void OnDebateStart(Person a, Person b)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DebateStart, a, b));
        }

        void OnDebateChallengeRequest(Person a, Person b)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DebateChallenge, a, b));
        }

        /// <summary>
        /// 单挑结算完成（OnDuelFinished）。
        /// 与 OnDuelEnd 的区别见 Init 里的订阅说明：两个都订，靠 IsPlaying 去重。
        /// </summary>
        /// <param name="duel">单挑对象</param>
        void OnDuelFinished(Sango.Core.Duel.Duel duel)
        {
            EvaluateKind(EventTriggerKind.DuelFinished, null);
        }

        void OnCityJobResult(City city, int result, Person[] persons, Sango.Core.Tools.OverrideData<int> data)
        {
            EvaluateKind(EventTriggerKind.CityJobResult, city);
        }

        void OnCityJobCounterResult(City city, int result, Person[] persons, Sango.Core.Tools.OverrideData<int> data)
        {
            EvaluateKind(EventTriggerKind.CityJobCounterResult, city);
        }

        void OnCityGainGoldHarvest(City city, Sango.Core.Tools.OverrideData<int> data)
        {
            EvaluateKind(EventTriggerKind.CityGainGoldHarvest, city);
        }

        void OnCityGainFoodHarvest(City city, Sango.Core.Tools.OverrideData<int> data)
        {
            EvaluateKind(EventTriggerKind.CityGainFoodHarvest, city);
        }

        void OnDiplomacyBreakAlliance(Force a, Force b, bool success)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DiplomacyBreakAlliance, a, b));
        }

        void OnDiplomacyAllianceRequest(Force a, Force b, bool success)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DiplomacyAllianceRequest, a, b));
        }

        void OnDiplomacyTruceRequest(Force a, Force b, bool success)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DiplomacyTruceRequest, a, b));
        }

        void OnDiplomacyRequestTechnique(Force a, Force b, int amount, bool success)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DiplomacyRequestTechnique, a, b));
        }

        void OnDiplomacyRequestTroops(Force a, Force b, int amount, bool success)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DiplomacyRequestTroops, a, b));
        }

        void OnDiplomacyTrade(Force a, Force b, bool success)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DiplomacyTrade, a, b));
        }

        void OnDiplomacyRansom(Force a, Force b, int amount, bool success)
        {
            EvaluateKindInternal(new TriggerArgs(EventTriggerKind.DiplomacyRansom, a, b));
        }

        #endregion

        #region 候选评估与播放

        /// <summary>
        /// 评估某个触发时机的全部候选事件，命中即播放。
        ///
        /// 命中后停止本次遍历，其余候选在下一次同类通知时重新评估。
        /// </summary>
        /// <param name="kind">触发时机</param>
        /// <param name="entity">hook 注入的事件实体（可为 null）</param>
        /// <returns>是否成功播放了一个事件</returns>
        public bool EvaluateKind(EventTriggerKind kind, SangoObject entity)
        {
            return EvaluateKind(kind, entity, false);
        }

        /// <summary>
        /// 多实体 + 格子注入版本（供单挑双方、外交双方、建造选址这类 hook 使用）。
        ///
        /// 【约定】entities 的第 0 个等价于旧的 entity；
        /// 事件里的 <see cref="EventSlotSource.EventEntity"/> 取第 1 个，
        /// EventEntity2/3/4 依次取后续元素；cell 供 Type = Cell 的槽位使用。
        /// 数组里允许出现 null（hook 的某些参数天然可空），槽位解析会按"取不到"处理。
        /// </summary>
        /// <param name="kind">触发时机</param>
        /// <param name="entities">hook 注入的实体数组（可含 null）</param>
        /// <param name="cell">hook 注入的格子（可为 null）</param>
        /// <returns>是否成功播放了一个事件</returns>
        public bool EvaluateKind(EventTriggerKind kind, SangoObject[] entities, Cell cell)
        {
            return EvaluateKindInternal(new TriggerArgs(kind, null, cell: cell, entities: entities));
        }

        /// <summary>
        /// 评估某个触发时机的全部候选事件，命中即播放（带紧急模式）。
        /// </summary>
        /// <param name="kind">触发时机</param>
        /// <param name="entity">hook 注入的事件实体（可为 null）</param>
        /// <param name="urgent">true = 跳过"让路暂缓"，立刻试播。
        /// 仅用于"主循环马上就要停住、暂缓等于永久丢失"的场合（统一天下）。</param>
        /// <returns>是否成功播放了一个事件</returns>
        public bool EvaluateKind(EventTriggerKind kind, SangoObject entity, bool urgent)
        {
            return EvaluateKindInternal(new TriggerArgs(kind, entity), urgent);
        }

        bool EvaluateKindInternal(in TriggerArgs args, bool urgent = false)
        {
            if (DisableScenarioEvents || !database.Loaded || IsPlaying) return false;

            bool switchOn = Enabled;
            var candidates = database.GetOrdered(args.kind, !switchOn);
            // 全库无此类型时无需占用暂缓队列。仅开关关闭时仍保留原有重试机会。
            if (candidates.Length == 0 && (switchOn || database.GetByKind(args.kind).Count == 0))
                return false;

            if (!urgent && IsBlockedByOtherPresentation())
            {
                // 调用者可在返回后复用传入数组，跨回合前保留独立副本。
                if (args.entities != null)
                    Defer(new TriggerArgs(args.kind, null, cell: args.cell, jobResult: args.jobResult,
                        entities: (SangoObject[])args.entities.Clone()));
                else
                    Defer(args);
                return false;
            }

            // 单独限制终局通知，常规预算耗尽时仍能处理结局。
            bool ending = urgent && args.kind == EventTriggerKind.WorldUnified;
            int endingChecks = 0;
            for (int i = 0; i < candidates.Length; i++)
            {
                EventDefinition candidate = candidates[i];
                if (!candidate.Enabled) continue;
                if (ending)
                {
                    if (++endingChecks > MaxEventEvalPerTurn) return false;
                }
                else if (evaluatedThisTurn >= MaxEventEvalPerTurn)
                {
                    if (!reportedBudgetLimit)
                    {
                        reportedBudgetLimit = true;
                        Log.Info($"剧本事件：本回合求值预算已用尽（{MaxEventEvalPerTurn}），跳过剩余候选");
                    }
                    return false;
                }
                if (!ending) evaluatedThisTurn++;
                if (TryFireCandidate(candidate, args)) return true;
            }
            return false;
        }

        /// <summary>
        /// 是否被"别人的演出"占着，轮不到我们开窗口。
        ///
        /// 两个判据：
        ///   1. <c>GameDialog.HasCurrent</c> —— 已经有对话窗口在占位。这是**真正的冲突面**：
        ///      两套体系最终都落到同一个 GameDialog 队列上。
        ///   2. <c>RenderEvent.HasPendingAfterCurrent</c> —— 旧体系当前这项演完之后**后面还有戏**。
        ///      只看"旧体系有没有在播"是不行的：移动演出是"路径每格排一个事件"，
        ///      长距离行军期间它一直非空闲，会把所有事件都推到下一回合。
        ///      而当前项正在播本身并不冲突（它没开对话框），冲突的是接下来还要开。
        /// </summary>
        /// <returns>true = 需要让路</returns>
        bool IsBlockedByOtherPresentation()
        {
            GameDialog dialog = GameDialog.Instance;
            if (dialog != null && dialog.HasCurrent) return true;

            Sango.Render.RenderEvent renderEvent = Sango.Render.RenderEvent.Instance;
            if (renderEvent != null && renderEvent.EventCount > 0) return true;

            return false;
        }

        /// <summary>
        /// 把一次触发放进暂缓队列，等下一回合开始重试。
        /// </summary>
        void Defer(in TriggerArgs args)
        {
            if (deferredTriggers.Count >= MaxDeferredTriggers)
            {
                // 只计数，不在这里打日志：TroopLeaveCell 每移一格就触发一次，
                // 队列一满就会逐条 Warning 刷屏，真正的线索反而被淹没。
                // 汇总出口见 ReportDeferredStats（每回合最多一条）。
                deferredDropCount++;
                return;
            }

            deferredTriggers.Add(args);
            deferredAddCount++;
        }

        /// <summary>
        /// 重试暂缓队列。在 OnTurnStart 调用 —— 那是一个天然的"安静点"：
        /// 上一回合的所有演出（含 AI 行军）都已经结束。
        /// </summary>
        void DrainDeferred()
        {
            if (drainingDeferred || deferredTriggers.Count == 0) return;

            drainingDeferred = true;
            try
            {
                // 新通知写入另一份列表。重试结束后释放已消费的对象引用。
                var snapshot = deferredTriggers;
                deferredTriggers = deferBuffer;
                deferBuffer = snapshot;

                for (int i = 0; i < deferBuffer.Count; i++)
                {
                    if (IsPlaying || IsBlockedByOtherPresentation())
                    {
                        for (int j = i; j < deferBuffer.Count; j++)
                            Defer(deferBuffer[j]);
                        break;
                    }
                    EvaluateKindInternal(deferBuffer[i]);
                }
            }
            finally
            {
                deferBuffer.Clear();
                drainingDeferred = false;
            }
        }

        /// <summary>
        /// 汇总上一回合的暂缓 / 丢弃情况（**每回合最多一条日志**）。
        ///
        /// 为什么汇总而不是逐条：
        ///   · TroopLeaveCell / TroopEnterCell 是**按格**触发的，AI 大军行军一回合几十上百次；
        ///   · 旧体系的移动演出又是"路径每格排一个事件"，一旦演出长时间不结束
        ///     （<see cref="IsBlockedByOtherPresentation"/> 持续为 true），暂缓队列会瞬间填满；
        ///   · 逐条 Warning 会把控制台刷爆，"为什么被挡"这条关键信息反而看不见。
        /// 因此 Defer 只累加计数，由本方法在回合开始时统一输出一次。
        /// </summary>
        void ReportDeferredStats()
        {
            if (deferredDropCount > 0)
            {
                Log.Warning($"剧本事件：上回合暂缓队列已满（上限 {MaxDeferredTriggers} 项），" +
                            $"新增 {deferredAddCount} 项、丢弃 {deferredDropCount} 次触发，" +
                            $"当前队列 {deferredTriggers.Count} 项。" +
                            "持续出现说明旧体系的演出长时间不结束（移动演出按格排队）。");
            }
            else if (deferredAddCount > 0)
            {
                Log.Info($"剧本事件：上回合暂缓 {deferredAddCount} 项，当前队列 {deferredTriggers.Count} 项");
            }

            deferredAddCount = 0;
            deferredDropCount = 0;
        }

        /// <summary>
        /// 尝试触发一个事件：逐层过闸（启用 → 触发次数 → 冷却 → 年份 → 密度 → 剧本过滤
        /// → 槽位绑定 → 条件树 → 概率），全通过才播。
        /// </summary>
        /// <param name="def">事件定义</param>
        /// <param name="kind">触发时机</param>
        /// <param name="entity">hook 注入的实体</param>
        /// <returns>是否已开始播放</returns>
        public bool TryFireEvent(EventDefinition def, EventTriggerKind kind, SangoObject entity)
        {
            return TryFireCandidate(def, new TriggerArgs(kind, entity));
        }

        /// <summary>
        /// 尝试触发一个事件（多实体 + 格子版本）。
        /// 具体的闸门顺序见旧重载上方注释，两者共用同一份实现。
        /// </summary>
        /// <param name="def">事件定义</param>
        /// <param name="kind">触发时机</param>
        /// <param name="entities">注入的实体数组（可为 null）</param>
        /// <param name="cell">注入的格子（可为 null）</param>
        /// <returns>是否已开始播放</returns>
        public bool TryFireEvent(EventDefinition def, EventTriggerKind kind, SangoObject[] entities, Cell cell)
        {
            return TryFireCandidate(def, new TriggerArgs(kind, null, cell: cell, entities: entities));
        }

        bool TryFireCandidate(EventDefinition def, in TriggerArgs args)
        {
            SangoObject entity = args.entity;

            if (def == null) return false;

            // 闸门未通过的统一出口：记录 LastFailReason；打开了 DebugLog 的事件额外打一行"卡在哪一步"。
            // 用局部函数是为了不把十几处 return 各写一遍日志，也避免有人改漏。
            bool Fail(EventRunState st, string step, string reason)
            {
                if (st != null) st.LastFailReason = reason;
                if (def.DebugLog) Log.Info($"[事件调试] {def} 未触发 @{step}：{reason}");
                return false;
            }

            if (!def.Enabled)
            {
                if (def.DebugLog) Log.Info($"[事件调试] {def} 未触发 @事件开关：Enabled = false");
                return false;
            }

            // 总开关。EvaluateKind 已挡过一道，这里再挡是为了覆盖"绕过 EvaluateKind 直接调本方法"
            // 的调用方（例如以后调试面板想单独重试某个事件）。
            //
            // 固定游戏事件（AlwaysEnabled）例外：它们承担结局 / 流程完整性，不受玩家开关影响。
            // 判断必须放在 def 判空之后 —— 先取 def.AlwaysEnabled 就是空引用。
            if (!Enabled && !def.AlwaysEnabled)
            {
                if (def.DebugLog) Log.Info($"[事件调试] {def} 未触发 @总开关：剧本事件总开关已关闭");
                return false;
            }

            if (IsPlaying)
            {
                if (def.DebugLog) Log.Info($"[事件调试] {def} 本次跳过：已有别的事件在播放");
                return false;
            }

            EventTriggerDef trigger = def.Trigger;
            if (trigger == null) return false;

            EventRunState state = GetState(def.Id, true);
            if (state == null) return false;

            // ① 触发次数上限（Once / MaxFireCount）
            if (trigger.IsExhausted(state.FireCount))
                return Fail(state, "①触发次数", "触发次数已用尽");

            // ② 冷却
            int curTurn = Scenario.Cur != null && Scenario.Cur.Info != null ? Scenario.Cur.Info.turnCount : 0;
            if (trigger.CooldownTurns > 0 && state.LastFireTurn >= 0
                && curTurn - state.LastFireTurn < trigger.CooldownTurns)
            {
                return Fail(state, "②冷却",
                    state.DescribeFailure(EventRunState.Failure.Cooldown, trigger.CooldownTurns - (curTurn - state.LastFireTurn)));
            }

            // ②-2 工作类型 / 结果过滤。
            // 调试面板的强制触发走 FireEventNow（它不经过本方法），因此不需要额外的跳过开关。
            if (!MatchJobFilter(def, entity, args.jobResult, out string jobReason))
                return Fail(state, "②工作类型/结果过滤", jobReason);

            // ③ 年份索引（二级裁剪：把大部分历史事件在本年份直接排除）
            int curYear = Scenario.Cur != null && Scenario.Cur.Info != null ? Scenario.Cur.Info.year : 0;
            if (!trigger.MatchYear(curYear))
                return Fail(state, "③年份索引", state.DescribeFailure(EventRunState.Failure.Year,
                    curYear, trigger.EarliestYear, trigger.LatestYear));

            // ④ 作用域
            if (!MatchScope(def, entity, args.cell))
                return Fail(state, "④作用域", state.DescribeFailure(EventRunState.Failure.Scope, (int)trigger.Scope));

            // ⑤ 剧本绑定过滤
            int scenarioId = Scenario.Cur != null && Scenario.Cur.Info != null ? Scenario.Cur.Info.id : 0;
            if (!EventDatabase.MatchScenarioFilter(def, scenarioStartYear, scenarioId))
                return Fail(state, "⑤剧本过滤", "当前剧本不适用该事件");

            // ⑥ 密度控制（Critical 级不受限）
            if (def.Level != EventLevel.Critical && firedThisTurn >= MaxEventFirePerTurn)
                return Fail(state, "⑥密度控制", state.DescribeFailure(EventRunState.Failure.Density, MaxEventFirePerTurn));

            // ⑦ 槽位绑定（失败即放弃，且不改任何世界状态）
            EventContext context = new EventContext
            {
                definition = def,
                state = state,
                fireCount = state.FireCount + 1,
                fireKind = args.kind,
                eventEntity = entity,
                eventEntities = args.CopyEntities(),
                eventCell = args.cell,
            };

            if (!EventSlotResolver.ResolveAll(def, context))
            {
                LogSlotBindings(def, context);
                return Fail(state, "⑦槽位绑定", context.slotFailReason ?? "槽位绑定失败");
            }
            // 绑定成功也打一份，方便确认"条件里的 Slot 到底绑到了谁"
            LogSlotBindings(def, context);

            // ⑧ 条件树
            context.database.fireCount = context.fireCount;
            context.database.eventId = def.Id;

            // DebugLog 打开时收集逐条判定过程；此时求值不短路，能把所有不满足项一次列全
            List<string> condTrace = def.DebugLog ? new List<string>() : null;
            if (!EventConditionEvaluator.Evaluate(def.Conditions, context.database, out string reason, condTrace))
            {
                LogConditionTrace(def, condTrace, reason);
                return Fail(state, "⑧条件树", reason);
            }
            if (def.DebugLog) Log.Info($"[事件调试] {def} 条件树全部满足（检查了 {condTrace.Count} 个节点）");

            // ⑨ 触发概率（放在最后：先过廉价闸门再掷骰，避免白白消耗随机数）
            if (trigger.Chance < 100)
            {
                if (trigger.Chance <= 0 || !GameRandom.Chance(trigger.Chance))
                    return Fail(state, "⑨触发概率", state.DescribeFailure(EventRunState.Failure.Chance, trigger.Chance));
            }

            // ⑩ 延迟播放。前置条件**全部满足之后**才登记，因为 DelayTurns 的语义是
            // "条件满足了，但先憋 N 回合再演"（用于事件余波、伏笔回收）。
            //
            // 复用定时队列（ScheduledEventItems）而不是自己记一个倒计时：
            // 那样它会随存档持久化、跨读档不丢，也不必再写一套推进逻辑。
            if (trigger.DelayTurns > 0)
            {
                if (HasPendingDelay(def.Id))
                {
                    // 条件持续满足时每回合都会走到这里，必须靠这个标记防重复登记
                    state.LastFailReason = "已登记延迟播放，等待到达触发回合";
                    return false;
                }

                ScheduleDelayed(def, context, trigger.DelayTurns);
                state.LastFailReason = $"已登记延迟播放（{trigger.DelayTurns} 回合后）";
                return false;
            }

            state.LastFailReason = null;
            return PlayEvent(def, context, state);
        }

        #region 调试日志（事件 DebugLog）

        /// <summary>
        /// 把条件树的逐条判定过程打进日志。
        /// 只在事件打开了 DebugLog 时输出；trace 为空（例如条件树本身就是空）时静默。
        /// </summary>
        /// <param name="def">事件定义</param>
        /// <param name="trace">逐条判定过程</param>
        /// <param name="failReason">整体结论</param>
        static void LogConditionTrace(EventDefinition def, List<string> trace, string failReason)
        {
            if (def == null || !def.DebugLog) return;

            if (trace == null || trace.Count == 0)
            {
                Log.Info($"[事件调试] {def} 条件树为空（或没有可追踪的节点），按恒成立处理");
                return;
            }

            Log.Info($"[事件调试] {def} 条件判定过程（共 {trace.Count} 行，√ 成立 / × 不成立）：");
            for (int i = 0; i < trace.Count; i++)
                Log.Info($"    {trace[i]}");

            if (!string.IsNullOrEmpty(failReason))
                Log.Info($"[事件调试] {def} 条件结论：{failReason}");
        }

        /// <summary>
        /// 把每个角色槽的绑定结果打进日志（绑到了谁 / 未绑定）。
        /// 条件里写错槽位 Key、或者人物已死亡导致绑定失败时，这是最快能看出来的地方。
        /// </summary>
        /// <param name="def">事件定义</param>
        /// <param name="context">事件上下文</param>
        static void LogSlotBindings(EventDefinition def, EventContext context)
        {
            if (def == null || !def.DebugLog || def.Slots == null || def.Slots.Count == 0) return;

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < def.Slots.Count; i++)
            {
                EventActorSlot slot = def.Slots[i];
                if (slot == null || string.IsNullOrEmpty(slot.Key)) continue;

                SangoObject obj = context != null ? context.GetSlot(slot.Key) : null;
                sb.Append("    ");
                sb.Append(slot.Key);
                sb.Append("（");
                sb.Append(slot.Type);
                sb.Append("）= ");
                sb.Append(obj != null ? obj.Name : "未绑定");
                if (slot.Optional) sb.Append(" [可选]");
                sb.Append('\n');
            }

            Log.Info($"[事件调试] {def} 槽位绑定：\n{sb}");
        }

        #endregion

        /// <summary>
        /// Trigger.DelayTurns 登记的待办用**负数** SourceEventId 做标记，
        /// 与事件里 Op:Schedule（正数）区分开 —— 两者语义不同（一个是"延迟自己"，一个是"安排别人"）。
        /// </summary>
        /// <param name="eventId">事件 Id</param>
        /// <returns>标记值</returns>
        static int DelaySourceMarker(int eventId) { return -eventId; }

        /// <summary>该事件是否已经登记了延迟播放（防止条件持续满足时反复登记）</summary>
        /// <param name="eventId">事件 Id</param>
        /// <returns>是否已有待办</returns>
        bool HasPendingDelay(int eventId)
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.ScheduledEvents == null) return false;

            int marker = DelaySourceMarker(eventId);
            List<ScheduledEventItem> items = scenario.ScheduledEvents;
            for (int i = 0; i < items.Count; i++)
            {
                ScheduledEventItem item = items[i];
                if (item != null && item.TargetEventId == eventId && item.SourceEventId == marker)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 登记延迟播放。
        ///
        /// 【为什么 cancelJson 传 null，而不是把事件自己的条件树塞进去】
        /// 条件树里可能有依赖"事件上下文"的条件（FireCountCompare / VarCompare 要读
        /// database.fireCount 与 database.eventId），而取消条件的求值路径
        /// <c>EventConditionEvaluator.IsCancelConditionMet</c> **不会设置这两个字段**，
        /// 于是 fireCount 会取默认 1、eventId 取 0，算出来的结果可能与真实情况不符。
        ///
        /// 不传取消条件反而更准确：待办到期后由 <c>FireScheduled</c> 走**正常求值路径**
        /// （它会把 fireCount / eventId 都设好）复核一遍条件，不满足就不播。
        /// 语义上与"余波"的直觉一致：到时局势已变，就不演了。
        /// </summary>
        /// <param name="def">事件定义</param>
        /// <param name="context">已解析好槽位的上下文</param>
        /// <param name="delayTurns">延迟回合数</param>
        void ScheduleDelayed(EventDefinition def, EventContext context, int delayTurns)
        {
            int chainId = def.Chain != null ? def.Chain.ChainId : 0;
            int stage = def.Chain != null ? def.Chain.Stage : 0;

            Schedule(def.Id, delayTurns, chainId, stage, context.boundSlots, null,
                DelaySourceMarker(def.Id));
        }

        /// <summary>
        /// 工作类型 / 结果过滤。
        ///
        /// 两条独立判据：
        ///   · <c>JobResults</c> —— 工作**结果码**，只有 JobSettled 时机带得出来。**优先用这条**。
        ///   · <c>JobTypes</c>   —— 工作**类型**，读 person.missionType。
        ///
        /// 【为什么 JobTypes 是容错而不是严格过滤】
        /// 项目 MissionType 里**没有"探索"这一项**：探索人才只记
        /// <c>CityJobType.Searching</c>（城池级的工作开销枚举），**从不写 person.missionType**。
        /// 所以对"探索完成"类事件，JobTypes 无论填什么都不可能命中。
        /// 早期版本甚至完全没实现这个字段，于是像 "Searching" 这种不存在的枚举名
        /// 会被静默忽略 —— 事件照常触发，但没人知道过滤其实没生效。
        /// 这里改为：**名称无法识别时按"不过滤"处理并告警**，避免一个笔误就让事件永久静默且毫无线索。
        /// 要精确判定"探索成功 / 一无所获"，请改用 JobSettled 时机 + JobResults。
        /// </summary>
        /// <param name="def">事件定义</param>
        /// <param name="entity">hook 注入的实体</param>
        /// <param name="currentJobResult">当前通知的工作结果，未提供时为 int.MinValue</param>
        /// <param name="reason">不通过时的中文原因</param>
        /// <returns>是否通过</returns>
        bool MatchJobFilter(EventDefinition def, SangoObject entity, int currentJobResult, out string reason)
        {
            reason = null;
            EventTriggerDef trigger = def.Trigger;

            // ① 结果码
            if (trigger.JobResults != null && trigger.JobResults.Count > 0)
            {
                if (currentJobResult == int.MinValue)
                {
                    reason = "本事件要求按工作结果码过滤，但本次触发不携带结果码（只有 JobSettled 时机才有）";
                    return false;
                }

                if (!trigger.JobResults.Contains(currentJobResult))
                {
                    reason = $"工作结果码 {currentJobResult} 不在允许列表内";
                    return false;
                }
            }

            // ② 工作类型
            if (trigger.JobTypes == null || trigger.JobTypes.Count == 0) return true;

            Person person = entity as Person;
            if (person == null)
            {
                reason = "本事件配了 JobTypes 过滤，但本次 hook 没有注入武将实体";
                return false;
            }

            int[] missions = trigger.GetMissionTypes(def);
            if (missions.Length == 0) return true;
            for (int i = 0; i < missions.Length; i++)
                if (missions[i] == person.missionType) return true;

            reason = $"武将当前任务 {person.missionType} 不在 JobTypes 列表内";
            return false;
        }

        /// <summary>作用域匹配</summary>
        /// <param name="def">事件定义</param>
        /// <param name="entity">hook 注入的实体</param>
        /// <param name="cell">事件发生时的格子</param>
        /// <returns>是否匹配</returns>
        bool MatchScope(EventDefinition def, SangoObject entity, Cell cell)
        {
            EventTriggerScope scope = def.Trigger.Scope;

            switch (scope)
            {
                case EventTriggerScope.AnyForce:
                    return true;

                case EventTriggerScope.PlayerForce:
                    {
                        // 按 hook 注入的实体类型逐级判断"这件事是不是玩家引起的"。
                        // 只判"场上有玩家势力"是不够的：那会让敌人的行为也触发玩家事件
                        // （三顾茅庐要求"玩家的人做完探索"，用敌将做探索不该触发）。
                        Force force = entity as Force;
                        if (force != null) return force.IsPlayer;

                        Person person = entity as Person;
                        if (person != null) return person.BelongForce != null && person.BelongForce.IsPlayer;

                        Troop troop = entity as Troop;
                        if (troop != null) return troop.BelongForce != null && troop.BelongForce.IsPlayer;

                        City city = entity as City;
                        if (city != null) return city.BelongForce != null && city.BelongForce.IsPlayer;

                        // hook 没带实体（TurnStart / MonthStart 等）时，退化为"场上存在玩家势力"
                        return HasPlayerForce();
                    }

                case EventTriggerScope.SpecificForce:
                {
                    Force owner = entity switch
                    {
                        Force f => f,
                        Person p => p.BelongForce,
                        Troop t => t.BelongForce,
                        City c => c.BelongForce,
                        _ => null
                    };
                    return owner != null && owner.Id == def.Trigger.ScopeId;
                }
                case EventTriggerScope.SpecificCity:
                {
                    City location = entity switch
                    {
                        City c => c,
                        Person p => p.CurrentCity,
                        Troop t => (cell ?? t.cell)?.BelongCity,
                        _ => null
                    };
                    return location != null && location.Id == def.Trigger.ScopeId;
                }

                default:
                    return true;
            }
        }

        /// <summary>是否已有玩家势力（按作用域的 PlayerForce 判定用）</summary>
        /// <returns>是否存在玩家势力</returns>
        bool HasPlayerForce()
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.forceSet == null) return false;

            for (int i = 0; i < scenario.forceSet.Count; i++)
            {
                Force force = scenario.forceSet[i];
                if (force != null && force.IsPlayer) return true;
            }
            return false;
        }

        /// <summary>
        /// 播放事件：把上下文交给 EventRunner，并在结束时回写触发次数。
        /// </summary>
        /// <param name="def">事件定义</param>
        /// <param name="context">运行时上下文</param>
        /// <param name="state">运行时状态</param>
        /// <returns>是否成功开始播放</returns>
        bool PlayEvent(EventDefinition def, EventContext context, EventRunState state)
        {
            // 【临时硬关】兜底：拦住所有未经过 EvaluateKind 的播放路径 ——
            // 定时事件队列（ProcessScheduledQueue）、强制触发（FireEventNow / TriggerEventById）、
            // 以及将来新增的任何直接调用点。
            // 返回 false 时各调用方都有自己的清理分支，runningEventId / firedThisTurn 会复位。
            if (DisableScenarioEvents) return false;

            EventRunner runner = EventRunner.Instance;
            if (runner == null)
            {
                Log.Error($"剧本事件 {def} 无法播放：EventRunner 系统不可用");
                return false;
            }

            int eventId = def.Id;
            int cooldown = def.Trigger != null ? def.Trigger.CooldownTurns : 0;

            // 必须先置位再 Play：runner.Play 会立即执行第一条指令，
            // 若整个事件只有效果（Silent 级），会在 Play 返回**之前**就结束并回调，
            // 那时 runningEventId 还是旧值，密度计数就会错。
            runningEventId = eventId;
            firedThisTurn++;

            try
            {
                if (!runner.PlayWithResult(def, context, ok => OnEventFinished(eventId, cooldown, ok)))
                {
                    OnEventFinished(eventId, cooldown, false);
                    return false;
                }
            }
            catch (System.Exception error)
            {
                OnEventFinished(eventId, cooldown, false);
                if (runner.Context == context) runner.Finish(false, "启动异常");
                Log.Error($"事件 {eventId} 启动失败：{error}");
                return false;
            }

            return true;
        }

        /// <summary>
        /// 事件播放结束的回调。
        /// 注意：只有正常播放完毕才计触发次数——
        /// 中止（槽位失效、异常）时不计，否则等价于"事件已发生但什么都没做"，还占掉了 Once 名额。
        /// </summary>
        /// <param name="eventId">事件 Id</param>
        /// <param name="cooldown">冷却回合数</param>
        /// <param name="success">是否正常结束</param>
        void OnEventFinished(int eventId, int cooldown, bool success)
        {
            if (runningEventId != eventId) return;
            runningEventId = 0;
            if (success) MarkFired(eventId, cooldown);
            else if (firedThisTurn > 0) firedThisTurn--;
        }

        /// <summary>
        /// 手动触发一个事件（调试面板"强制触发" / Op: CallEvent）。
        /// 会跳过触发次数、冷却、年份、密度这些闸门，但**仍求值条件树**。
        /// </summary>
        /// <param name="eventId">事件 Id</param>
        /// <returns>是否成功开始播放</returns>
        public bool FireEventNow(int eventId)
        {
            EventDefinition def = database.Get(eventId);
            if (def == null)
            {
                Log.Warning($"强制触发失败：找不到事件 {eventId}");
                return false;
            }

            if (IsPlaying)
            {
                Log.Warning($"强制触发失败：事件 {runningEventId} 正在播放");
                return false;
            }

            EventRunState state = GetState(eventId, true);
            EventContext context = new EventContext
            {
                definition = def,
                state = state,
                fireCount = state.FireCount + 1,
                fireKind = EventTriggerKind.ManualCall,
            };

            if (!EventSlotResolver.ResolveAll(def, context))
            {
                state.LastFailReason = context.slotFailReason ?? "槽位绑定失败";
                Log.Warning($"强制触发 {def} 失败：{state.LastFailReason}");
                return false;
            }

            context.database.fireCount = context.fireCount;
            context.database.eventId = def.Id;

            if (!EventConditionEvaluator.Evaluate(def.Conditions, context.database, out string reason))
            {
                state.LastFailReason = reason;
                Log.Warning($"强制触发 {def} 的条件未满足：{reason}");
                return false;
            }

            return PlayEvent(def, context, state);
        }

        /// <summary>
        /// 为 Op: CallEvent 构建子事件上下文（不启动新的播放，由 EventRunner 内联执行）。
        ///
        /// 与 <see cref="FireEventNow"/> 的区别：
        ///   · 不检查 IsPlaying —— 调用方本身就是正在播放的事件；
        ///   · 不占用 runningEventId、不计本回合事件密度（子事件属于同一场演出）；
        ///   · 仍然做槽位绑定与条件求值：子事件条件不满足时视为调用失败。
        /// </summary>
        /// <param name="eventId">子事件 Id</param>
        /// <param name="def">输出：事件定义</param>
        /// <param name="context">输出：已绑定槽位的上下文</param>
        /// <returns>是否可以内联执行</returns>
        public bool TryBuildCallContext(int eventId, out EventDefinition def, out EventContext context)
        {
            def = null;
            context = null;

            EventDefinition found = database.Get(eventId);
            if (found == null)
            {
                Log.Warning($"CallEvent 失败：找不到事件 {eventId}");
                return false;
            }

            EventRunState state = GetState(eventId, true);
            EventContext ctx = new EventContext
            {
                definition = found,
                state = state,
                fireCount = state != null ? state.FireCount + 1 : 1,
                fireKind = EventTriggerKind.ManualCall,
            };

            if (!EventSlotResolver.ResolveAll(found, ctx))
            {
                string reason = ctx.slotFailReason ?? "槽位绑定失败";
                if (state != null) state.LastFailReason = reason;
                Log.Warning($"CallEvent {found} 失败：{reason}");
                return false;
            }

            ctx.database.fireCount = ctx.fireCount;
            ctx.database.eventId = found.Id;

            if (!EventConditionEvaluator.Evaluate(found.Conditions, ctx.database, out string failReason))
            {
                if (state != null) state.LastFailReason = failReason;
                Log.Warning($"CallEvent {found} 的条件未满足：{failReason}");
                return false;
            }

            def = found;
            context = ctx;
            return true;
        }

        /// <summary>
        /// 子事件（Op: CallEvent）正常播完：计入触发次数。
        /// 刻意不碰 runningEventId —— 外层事件还在播。
        /// </summary>
        /// <param name="eventId">子事件 Id</param>
        public void NotifyCalledEventFinished(int eventId)
        {
            if (eventId <= 0) return;
            MarkFired(eventId, 0);
        }

        #endregion

        #region 运行时状态

        void InvalidateStateIndex()
        {
            indexedStates = null;
            indexedCount = 0;
            statePositions.Clear();
        }

        void RebuildStateIndex(List<EventRunState> states)
        {
            statePositions.Clear();
            for (int i = 0; i < states.Count; i++)
            {
                EventRunState item = states[i];
                if (item != null) statePositions.TryAdd(item.EventId, i);
            }
            indexedStates = states;
            indexedCount = states.Count;
        }

        /// <summary>
        /// 取某个事件的运行时状态。
        /// </summary>
        /// <param name="eventId">事件 Id</param>
        /// <param name="createIfMissing">不存在时是否创建</param>
        /// <returns>运行时状态；不存在且不创建时返回 null</returns>
        public EventRunState GetState(int eventId, bool createIfMissing)
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null) return null;

            if (scenario.EventStates == null)
            {
                if (!createIfMissing) return null;
                scenario.EventStates = new List<EventRunState>();
            }

            List<EventRunState> states = scenario.EventStates;
            // 全局旗标与小型剧本常命中表头。
            if (states.Count != 0 && states[0]?.EventId == eventId) return states[0];
            if (indexedStates != states || indexedCount != states.Count)
                RebuildStateIndex(states);

            if (statePositions.TryGetValue(eventId, out int index))
            {
                EventRunState existing = states[index];
                if (existing != null && existing.EventId == eventId) return existing;
                // 防御外部原地重排。正常写入只走下方追加路径。
                RebuildStateIndex(states);
                if (statePositions.TryGetValue(eventId, out index)) return states[index];
            }

            if (!createIfMissing) return null;
            var state = new EventRunState { EventId = eventId };
            states.Add(state);
            statePositions.Add(eventId, states.Count - 1);
            indexedCount = states.Count;
            return state;
        }

        /// <summary>读取某事件已触发的次数，从未触发返回 0</summary>
        /// <param name="eventId">事件 Id</param>
        /// <returns>触发次数</returns>
        public int GetFireCount(int eventId)
        {
            EventRunState state = GetState(eventId, false);
            return state != null ? state.FireCount : 0;
        }

        /// <summary>读取某事件的私有变量</summary>
        /// <param name="eventId">事件 Id</param>
        /// <param name="key">变量名</param>
        /// <param name="defaultValue">缺省值</param>
        /// <returns>变量值</returns>
        public int GetEventVar(int eventId, string key, int defaultValue = 0)
        {
            EventRunState state = GetState(eventId, false);
            return state != null ? state.GetVar(key, defaultValue) : defaultValue;
        }

        /// <summary>写入某事件的私有变量</summary>
        /// <param name="eventId">事件 Id</param>
        /// <param name="key">变量名</param>
        /// <param name="value">变量值</param>
        public void SetEventVar(int eventId, string key, int value)
        {
            EventRunState state = GetState(eventId, true);
            if (state != null) state.SetVar(key, value);
        }

        /// <summary>
        /// 读取全局旗标（跨事件共享，随存档持久化）。
        /// </summary>
        /// <param name="key">旗标名</param>
        /// <param name="defaultValue">缺省值</param>
        /// <returns>旗标值</returns>
        public bool GetGlobalFlag(string key, bool defaultValue = false)
        {
            EventRunState state = GetState(GlobalStateEventId, false);
            return state != null ? state.GetFlag(key, defaultValue) : defaultValue;
        }

        /// <summary>
        /// 写入全局旗标（跨事件共享，随存档持久化）。
        /// </summary>
        /// <param name="key">旗标名</param>
        /// <param name="value">旗标值</param>
        public void SetGlobalFlag(string key, bool value)
        {
            EventRunState state = GetState(GlobalStateEventId, true);
            if (state == null)
            {
                // 没有剧本时静默丢弃会让写旗标的效果"看起来成功了其实没生效"，
                // 这里明确报错，避免排查时毫无线索
                Log.Warning($"写入全局旗标失败（当前没有加载中的剧本）：{key} = {value}");
                return;
            }
            state.SetFlag(key, value);
        }

        /// <summary>
        /// 标记某事件已触发一次（写回触发次数与上次触发回合）。
        /// 注意：只应在事件**成功播放完毕**后调用；播放中途异常时不得调用，
        /// 否则会等价于"事件已发生但什么都没做"。
        /// </summary>
        /// <param name="eventId">事件 Id</param>
        /// <param name="cooldownTurns">触发后记录的冷却回合数（仅用于调试展示）</param>
        public void MarkFired(int eventId, int cooldownTurns)
        {
            EventRunState state = GetState(eventId, true);
            if (state == null) return;

            state.FireCount++;
            state.LastFireTurn = Scenario.Cur != null && Scenario.Cur.Info != null ? Scenario.Cur.Info.turnCount : -1;
        }

        #endregion

        #region 定时队列

        /// <summary>
        /// 登记一项定时待办：在 delayTurns 个回合后触发目标事件。
        /// 对应演出指令 Op: Schedule。
        /// </summary>
        /// <param name="targetEventId">目标事件 Id</param>
        /// <param name="delayTurns">延迟回合数（0 表示下一回合立即检查）</param>
        /// <param name="chainId">所属事件链 Id</param>
        /// <param name="stage">所属事件链阶段号</param>
        /// <param name="boundSlots">要继承的槽位绑定（只存类型 + Id，跨回合后重新解析）</param>
        /// <param name="cancelConditionJson">取消条件（序列化的条件树 JSON，可为 null）</param>
        /// <param name="sourceEventId">安排本项的事件 Id（日志追溯用）</param>
        public void Schedule(int targetEventId, int delayTurns, int chainId, int stage,
            List<BoundSlotRef> boundSlots, string cancelConditionJson, int sourceEventId)
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null)
            {
                Log.Error("登记定时事件失败：当前没有加载中的剧本");
                return;
            }

            if (scenario.ScheduledEvents == null)
                scenario.ScheduledEvents = new List<ScheduledEventItem>();

            int curTurn = scenario.Info != null ? scenario.Info.turnCount : 0;
            ScheduledEventItem item = new ScheduledEventItem
            {
                TargetEventId = targetEventId,
                FireTurn = curTurn + (delayTurns < 0 ? 0 : delayTurns),
                ChainId = chainId,
                Stage = stage,
                BoundSlots = boundSlots == null ? null : new List<BoundSlotRef>(boundSlots),
                CancelConditionJson = cancelConditionJson,
                SourceEventId = sourceEventId,
            };

            scenario.ScheduledEvents.Add(item);
            Log.Info($"登记定时事件：目标事件 {targetEventId}，将在第 {item.FireTurn} 回合触发（当前第 {curTurn} 回合，链 {chainId} 阶段 {stage}）");
        }

        /// <summary>
        /// 推进定时队列：把到达触发回合的待办项取出来执行。
        /// 由 OnTurnStart 调用，每回合一次。
        /// </summary>
        /// <param name="scenario">当前剧本</param>
        void ProcessScheduledQueue(Scenario scenario)
        {
            if (scenario == null || scenario.ScheduledEvents == null || scenario.ScheduledEvents.Count == 0)
                return;

            // 演出占用中就让路。注意**必须在这里 return、不能继续往下走**：
            // 下面的流程是"先 RemoveAt 再尝试播放"，一旦播放失败待办项就永久丢了。
            // 在这里拦住，待办项留在队列里，下回合再试。
            if (IsPlaying) return;
            if (IsBlockedByOtherPresentation()) return;

            List<ScheduledEventItem> items = scenario.ScheduledEvents;
            int curTurn = scenario.Info != null ? scenario.Info.turnCount : 0;

            // 倒序遍历：边遍历边移除，避免索引错位
            for (int i = items.Count - 1; i >= 0; i--)
            {
                ScheduledEventItem item = items[i];
                if (item == null)
                {
                    items.RemoveAt(i);
                    continue;
                }

                // 还没到触发回合，留着
                if (curTurn < item.FireTurn)
                    continue;

                items.RemoveAt(i);

                // 取消条件成立则丢弃（如"袁绍已灭亡，官渡余波不再发生"）
                if (EventConditionEvaluator.IsCancelConditionMet(item, out string cancelReason))
                {
                    Log.Info($"定时事件被取消：目标事件 {item.TargetEventId}（{cancelReason}）");
                    continue;
                }

                if (FireScheduled(item)) return;    // 一回合只推进一项，其余留到下回合
            }
        }

        /// <summary>
        /// 执行一个到期的定时待办：按"类型 + Id"重建槽位绑定后播放目标事件。
        /// </summary>
        /// <param name="item">待办项</param>
        /// <returns>是否成功开始播放</returns>
        bool FireScheduled(ScheduledEventItem item)
        {
            EventDefinition def = database.Get(item.TargetEventId);
            if (def == null)
            {
                Log.Warning($"定时事件触发失败：找不到事件 {item.TargetEventId}（{item.Describe()}）");
                return false;
            }

            EventRunState state = GetState(def.Id, true);

            EventContext context = new EventContext
            {
                definition = def,
                state = state,
                fireCount = state.FireCount + 1,
                fireKind = EventTriggerKind.ManualCall,
            };

            // 先恢复原实体，后续派生槽位才能读到它。已继承槽位不再抽签。
            InheritBoundSlots(item, context);
            if (!EventSlotResolver.ResolveAll(def, context, item.BoundSlots))
            {
                state.LastFailReason = context.slotFailReason ?? "槽位绑定失败";
                Log.Warning($"定时事件 {def} 因槽位失效放弃：{state.LastFailReason}");
                return false;
            }

            context.database.fireCount = context.fireCount;
            context.database.eventId = def.Id;

            if (!EventConditionEvaluator.Evaluate(def.Conditions, context.database, out string reason))
            {
                state.LastFailReason = reason;
                Log.Info($"定时事件 {def} 的条件未满足：{reason}");
                return false;
            }

            Log.Info($"定时事件到达触发点并开始播放：{item.Describe()}");
            return PlayEvent(def, context, state);
        }

        /// <summary>
        /// 把定时待办携带的槽位绑定重新解析并覆盖到上下文上。
        ///
        /// 逐条按 BoundSlotRef 里记录的**原始类型**重建——不能笼统当成 Person，
        /// 否则势力 / 城池 / 军团槽会全部解析失败（只需一次写错就很难查）。
        /// 已经失效的对象（武将在等待期间死了、部队解散了）会被跳过，
        /// 该槽位保持为空，由后续条件 / 效果自己判断。
        /// </summary>
        /// <param name="item">待办项</param>
        /// <param name="context">运行时上下文</param>
        void InheritBoundSlots(ScheduledEventItem item, EventContext context)
        {
            if (item.BoundSlots == null || item.BoundSlots.Count == 0) return;

            Scenario scenario = Scenario.Cur;
            int failed = 0;

            for (int i = 0; i < item.BoundSlots.Count; i++)
            {
                BoundSlotRef slotRef = item.BoundSlots[i];
                if (string.IsNullOrEmpty(slotRef.Key)) continue;

                var target = context.definition?.GetSlot(slotRef.Key);
                if (target != null && target.Type != slotRef.Type) continue;
                SangoObject obj = slotRef.Resolve(scenario);
                if (obj == null)
                {
                    failed++;
                    continue;
                }

                context.BindSlot(slotRef.Key, slotRef.Type, obj);
            }

            if (failed > 0)
                Log.Warning($"定时事件继承槽位时 {failed} 个对象已失效（{item.Describe()}）");
        }

        /// <summary>当前待办的定时事件数量（调试面板用）</summary>
        public int ScheduledCount
        {
            get
            {
                Scenario scenario = Scenario.Cur;
                return scenario != null && scenario.ScheduledEvents != null ? scenario.ScheduledEvents.Count : 0;
            }
        }

        #endregion
    }
}
