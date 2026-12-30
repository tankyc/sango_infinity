/*
 * 文件名：EventRunner.cs
 * 描述：事件执行器——驱动演出指令流的状态机（指令实现见 EventRunnerOps.cs）
 * 创建日期：2026-09-26
 * 最后修改：2026-09-26
 */

using Sango.Core.Duel;
using System;
using System.Collections.Generic;

namespace Sango.Core.Event
{
    /// <summary>
    /// 事件执行器。
    ///
    /// 【为什么是 GameSystem 而不是协程】
    /// 演出过程中需要等待三类外部输入：对话框关闭、玩家选择肢、单挑结束。
    /// 用协程就得把"等待期间玩家读档 / 关窗口"的清理写得到处都是；
    /// 做成 GameSystem 入栈后，退出时 `OnDestroy` 天然是一个统一的收尾点，
    /// 且 `Update()` 每帧被系统栈驱动，不需要自己管 MonoBehaviour 生命周期。
    ///
    /// 【为什么只用一条指令流 + Label/Jump，而不是嵌套树】
    /// 编辑器里可以直接上下拖拽调整顺序；"跳过某段""回到某段"天然可表达；
    /// 心智与剧本脚本一致，Mod 作者容易上手。
    ///
    /// 【失败兜底】任何指令抛异常都只记日志并跳到下一条，绝不中断整个事件——
    /// 玩家不该因为一条配置笔误而卡在无法操作的状态。
    /// </summary>
    [GameSystem(order = 910)]
    public partial class EventRunner : GameSystem
    {
        /// <summary>单例入口（本类由 GameSystemManager 反射创建）</summary>
        public static EventRunner Instance
        {
            get { return GameSystem.GetSystem<EventRunner>(); }
        }

        /// <summary>当前运行时上下文；空闲时为 null</summary>
        public EventContext Context { get; private set; }

        /// <summary>指令流</summary>
        List<EventStage> stages;

        /// <summary>程序计数器（指向下一条待执行指令）</summary>
        int pc;

        /// <summary>Label 名 → 指令下标</summary>
        Dictionary<string, int> labels;

        /// <summary>是否在等待外部输入（对话关闭 / 选择肢 / 单挑结束）</summary>
        bool waiting;

        /// <summary>Wait 指令的剩余秒数</summary>
        float waitTimer;

        /// <summary>是否已中止（槽位失效、异常等），中止后不再推进</summary>
        bool aborted;

        /// <summary>
        /// 事件开始前的镜头状态（位置 + 距离）。
        /// 演出里用 Camera 指令推镜头后，事件结束自动还原，避免玩家回到大地图时视角被留在别处。
        /// </summary>
        bool cameraCaptured;

        /// <summary>事件开始前的镜头中心</summary>
        UnityEngine.Vector3 cameraSavedPosition;

        /// <summary>事件开始前的镜头距离</summary>
        float cameraSavedDistance;
        UnityEngine.Vector3 cameraSavedRotation;
        float cameraSavedPitch;

        /// <summary>本次事件是否保留镜头（Camera 指令 Persist=true 时置位）</summary>
        bool cameraPersist;

        /// <summary>
        /// 嵌套调用栈（Op: CallEvent）。
        /// 栈顶是"父事件被挂起的位置"，子事件播完后原样恢复。
        /// </summary>
        readonly Stack<CallFrame> callStack = new Stack<CallFrame>();

        /// <summary>嵌套调用最大深度：防止 A 调 B、B 又调 A 的递归成环</summary>
        const int MaxCallDepth = 8;

        /// <summary>当前嵌套深度（调试面板用）</summary>
        public int CallDepth { get { return callStack.Count; } }

        /// <summary>嵌套调用的一帧：父事件被挂起时的执行位置与演出设置</summary>
        class CallFrame
        {
            /// <summary>父事件上下文（槽位 / 变量）</summary>
            public EventContext context;

            /// <summary>父事件指令流</summary>
            public List<EventStage> stages;

            /// <summary>父事件程序计数器（已指向 CallEvent 的下一条）</summary>
            public int pc;

            /// <summary>父事件的 Label 索引</summary>
            public Dictionary<string, int> labels;

            /// <summary>父事件是否处于"跳过演出"状态</summary>
            public bool skipPresentation;
        }

        /// <summary>
        /// 播放结束回调（无论正常结束还是中止都会调用一次）。
        /// 必须写成 System.Action：本文件在 Sango.Core.Event 下，
        /// 而 Sango.Core 里有一个 Action **命名空间**，写裸 Action 会被解析成命名空间（CS0118）。
        /// </summary>
        System.Action<bool> onFinished;

        /// <summary>本事件累计收集到的"结果情报"消息</summary>
        readonly List<string> resultMessages = new List<string>();

        /// <summary>是否正在播放事件</summary>
        public bool IsRunning { get { return Context != null; } }

        /// <summary>当前是否正在等待计时结束或外部输入（调试面板用）</summary>
        public bool IsWaiting { get { return waiting || waitTimer > 0f; } }

        /// <summary>当前指令下标（调试面板用）</summary>
        public int ProgramCounter { get { return pc; } }

        /// <summary>本事件收集到的结果情报（调试面板 / 结算弹窗用）</summary>
        public List<string> ResultMessages { get { return resultMessages; } }

        #region 播放入口

        /// <summary>
        /// 开始播放一个事件。
        /// </summary>
        /// <param name="definition">事件定义</param>
        /// <param name="context">已绑定好槽位的运行时上下文</param>
        /// <param name="finished">播放结束回调（正常结束与中止都会调用一次）</param>
        /// <returns>是否成功开始播放</returns>
        public bool Play(EventDefinition definition, EventContext context, System.Action finished)
            => PlayWithResult(definition, context, _ => finished?.Invoke());

        internal bool PlayWithResult(EventDefinition definition, EventContext context, System.Action<bool> finished)
        {
            if (definition == null || context == null) return false;

            if (IsRunning)
            {
                // 同一时刻只允许一个事件播放（演出独占输入，并发会互相覆盖窗口）
                Log.Warning($"事件 {definition} 未能播放：已有事件 {Context.definition} 正在播放");
                return false;
            }

            Context = context;
            skipPresentation = definition.Level == EventLevel.Silent;
            stages = definition.Stages;
            pc = 0;
            waiting = false;
            waitTimer = 0f;
            aborted = false;
            onFinished = finished;
            resultMessages.Clear();

            CaptureCameraState();

            BuildLabelIndex();

            Log.Info($"事件开始播放：{definition}（共 {(stages != null ? stages.Count : 0)} 条指令）");

            // 入栈：从此每帧由系统栈驱动 Update()
            Push();

            // 第一条指令立即执行，避免第一帧空转导致"点了没反应"的观感
            Step();

            return true;
        }

        /// <summary>
        /// 内联执行另一个事件（Op: CallEvent）。
        ///
        /// 当前事件被压栈挂起，子事件从第一条指令开始播；子事件 End 或播完后自动回到
        /// 父事件的下一条指令。两边的 Context 相互独立（槽位 / 私有变量不共享），
        /// 需要跨事件共享状态请用全局旗标（SetFlag）。
        /// </summary>
        /// <param name="eventId">子事件 Id</param>
        /// <returns>是否成功切入子事件（找不到事件 / 条件不满足 / 超过深度时返回 false，父事件继续）</returns>
        public bool CallSubEvent(int eventId)
        {
            if (Context == null) return false;

            if (callStack.Count >= MaxCallDepth)
            {
                Log.Warning($"事件 {Context.definition} 的 CallEvent 嵌套超过 {MaxCallDepth} 层（疑似递归调用事件 {eventId}），已忽略");
                return false;
            }

            ScenarioEventManager manager = ScenarioEventManager.Instance;
            EventDefinition def;
            EventContext childContext;
            if (manager == null || !manager.TryBuildCallContext(eventId, out def, out childContext))
                return false;

            callStack.Push(new CallFrame
            {
                context = Context,
                stages = stages,
                pc = pc,
                labels = labels,
                skipPresentation = skipPresentation,
            });

            Log.Info($"事件 {Context.definition} 嵌套调用事件 {def}（深度 {callStack.Count}，共 {callStack.Count + 1} 层）");

            Context = childContext;
            stages = def.Stages;
            pc = 0;
            // 必须置空：BuildLabelIndex 会 Clear 复用同一个字典，直接清会把父事件的索引毁掉
            labels = null;
            BuildLabelIndex();

            // skipPresentation 不重置：父事件被 SkipAll 时子事件也不该演出
            return true;
        }

        /// <summary>
        /// 从子事件返回父事件，恢复挂起时的执行位置。
        /// </summary>
        /// <param name="countFired">是否把子事件计入触发次数（中止不计，与顶层事件一致）</param>
        void ReturnToCaller(bool countFired)
        {
            CallFrame frame = callStack.Pop();

            if (countFired)
            {
                ScenarioEventManager manager = ScenarioEventManager.Instance;
                if (manager != null) manager.NotifyCalledEventFinished(Context.definition.Id);
            }

            Context = frame.context;
            stages = frame.stages;
            pc = frame.pc;
            labels = frame.labels;
            // "跳过演出"是单向的：子事件里触发过 SkipAll 时，父事件也不该再演下去
            skipPresentation = frame.skipPresentation || skipPresentation;
            waiting = false;
            waitTimer = 0f;
        }

        /// <summary>
        /// 当前指令流走到尽头（End 或越界）。
        /// 有父事件则回到父事件继续执行并返回 true；没有父事件则整体结束并返回 false。
        /// </summary>
        /// <param name="success">是否正常结束</param>
        /// <param name="reason">中文原因（日志用）</param>
        /// <returns>是否只结束了子事件（调用方需要继续跑指令循环）</returns>
        internal bool CompleteEvent(bool success, string reason)
        {
            if (callStack.Count > 0)
            {
                ReturnToCaller(success);
                return true;
            }

            Finish(success, reason);
            return false;
        }

        /// <summary>建立 Label → 下标索引（一次遍历，避免每次 Jump 都线性查找）</summary>
        void BuildLabelIndex()
        {
            if (labels == null) labels = new Dictionary<string, int>();
            labels.Clear();

            if (stages == null) return;
            for (int i = 0; i < stages.Count; i++)
            {
                EventStage stage = stages[i];
                if (stage == null || stage.Op != EventOpType.Label) continue;

                string name = stage.GetString("Name");
                if (string.IsNullOrEmpty(name)) continue;

                if (labels.ContainsKey(name))
                {
                    Log.Warning($"事件 {Context.definition} 存在重复的 Label：{name}（后者被忽略）");
                    continue;
                }
                labels[name] = i;
            }
        }

        /// <summary>
        /// 记录事件开始前的镜头状态。
        /// 取不到地图（调试/无渲染环境）时只标记未捕获，后续还原自动跳过。
        /// </summary>
        void CaptureCameraState()
        {
            cameraCaptured = false;
            cameraPersist = false;
            cameraSavedPosition = UnityEngine.Vector3.zero;
            cameraSavedDistance = 0f;

            Sango.Render.MapRender map = Sango.Render.MapRender.Instance;
            if (map == null || map.mapCamera == null) return;

            cameraSavedPosition = map.mapCamera.position;
            cameraSavedDistance = map.mapCamera.distance;
            cameraSavedRotation = map.mapCamera.lookRotate;
            cameraSavedPitch = map.mapTopView?.UserPitch ?? -1;
            cameraCaptured = true;
        }

        /// <summary>
        /// 还原事件开始前的镜头。
        /// Camera 指令带 Persist=true 时保留演出最后定格的位置（例如结局画面想让玩家看战场）。
        /// </summary>
        void RestoreCameraState()
        {
            if (!cameraCaptured) return;

            cameraCaptured = false;
            bool persist = cameraPersist;
            cameraPersist = false;
            if (persist) return;

            Sango.Render.MapRender map = Sango.Render.MapRender.Instance;
            if (map == null || map.mapCamera == null) return;

            // 0.4 秒回拉：比瞬间跳回更不容易让人晕，也不会拖到玩家已经点开菜单
            if (cameraSavedDistance > map.mapCamera.limitDistance.y)
            {
                map.SetCamera(cameraSavedPosition, cameraSavedRotation, cameraSavedDistance, -1, cameraSavedPitch);
                return;
            }
            map.MoveCameraTo(cameraSavedPosition, 0.4f);
            if (cameraSavedDistance > 0f) map.mapCamera.distance = cameraSavedDistance;
        }

        #endregion

        #region 驱动

        /// <summary>
        /// 是否在等单挑 / 舌战结束。
        /// 刻意用"每帧轮询状态"而不是订阅 GameEvent.OnDuelEnd：
        /// 单挑可能被玩家中途取消、也可能因前置校验失败根本没启动，
        /// 轮询最终状态不会漏事件、也不会因订阅未解绑而泄漏。
        /// </summary>
        bool waitingDuel;

        // 在下一次 Update 查看原窗口是否仍开着，不覆盖其他系统的关闭回调。
        UGUIWindow.OpenSession? waitingWindow;

        /// <summary>
        /// 结局界面（window_ending）的剩余展示时长（秒）。&gt;0 表示正在展示。
        ///
        /// 为什么把计时放在事件系统里，而不是给 window_ending 挂一个脚本：
        /// 该窗口只是个静态感谢画面（prefab 上没有任何 MonoBehaviour），
        /// 而事件系统此刻本就独占着流程、每帧都有 Update 在跑，
        /// 由它倒计时既不用改美术资产，也不会多出一个需要维护生命周期的组件。
        ///
        /// 计时期间事件保持 waiting，不推进任何指令；归零后收窗并返回开始页面。
        /// </summary>
        float endingCountdown;

        // 在正常游戏中跟随镜头和战斗的游戏时钟。暂停时仍让事件计时，
        // 并限制切换窗口、切回前台后的首帧步长。
        static float StageDeltaTime => UnityEngine.Time.timeScale > 0f
            ? UnityEngine.Time.deltaTime
            : UnityEngine.Mathf.Min(UnityEngine.Time.unscaledDeltaTime, UnityEngine.Time.maximumDeltaTime);

        /// <summary>每帧驱动：等待结束后继续推进指令流</summary>
        public override void Update()
        {
            if (Context == null) return;
            if (aborted) { Finish(false, "已中止"); return; }

            if (strike != null) { UpdateBattle(); return; }
            if (waitingWindow.HasValue)
            {
                if (waitingWindow.Value.IsOpen) return;
                waitingWindow = null;
                activePicture = null;
                SetWaiting(false);
                Step();
                return;
            }

            // 等单挑 / 舌战：两者都结束（且应战询问也已收尾）才算过
            if (waitingDuel)
            {
                // 注意：命名空间 Sango.Core.Duel 里同时有类 Duel，
                // 因此不能写成 Duel.DuelManager（会被解析成"类 Duel 的嵌套成员"）。
                bool dueling = DuelManager.Instance != null && DuelManager.Instance.IsDueling;
                if (!dueling && !DuelChallengeFlow.IsPending)
                {
                    waitingDuel = false;
                    waiting = false;
                }
                return;
            }

            // 结局界面倒计时（window_ending）：展示满若干秒后收窗并返回开始页面。
            // 必须排在 waiting 判断之前 —— 展示期间事件刻意保持 waiting，不会再有指令推进。
            if (endingCountdown > 0f)
            {
                endingCountdown -= UnityEngine.Time.unscaledDeltaTime;
                if (endingCountdown <= 0f)
                {
                    endingCountdown = 0f;
                    FinishEndingAndReturnToTitle();
                }
                return;
            }

            // 等待对话框 / 选择肢
            if (waiting) return;

            // 事件可能在剧本暂停期间播放。
            if (waitTimer > 0f)
            {
                waitTimer -= StageDeltaTime;
                if (waitTimer > 0f) return;
                waitTimer = 0f;
            }

            Step();
        }

        /// <summary>进入"等单挑结束"状态（供 Duel 指令调用）</summary>
        internal void SetWaitingDuel()
        {
            waitingDuel = true;
            waiting = true;
        }

        /// <summary>Step 重入锁。台词为空 / 窗口打开失败时，收尾回调是**同步**执行的，
        /// 会在 Step 内部再调一次 Step；没有这个锁就会递归出两套执行循环，指令被重复执行。</summary>
        bool stepping;

        /// <summary>
        /// 推进指令流。
        /// 循环执行"同步指令"直到遇到需要等待的指令或指令流结束——
        /// 这样台词/效果之间的衔接不会因为等一帧而显得卡顿。
        /// </summary>
        void Step()
        {
            if (stepping) return;
            if (Context == null) return;

            stepping = true;
            try
            {
                // 单次 Step 的指令上限：防止 Jump 成环导致死循环卡死整帧
                const int maxOpsPerStep = 256;
                int executed = 0;

                while (Context != null && !waiting && waitTimer <= 0f && !aborted)
                {
                    // 子事件播完会回到父事件，pc 指向父事件的下一条，这里自然继续循环
                    if (stages == null || pc < 0 || pc >= stages.Count)
                    {
                        if (!CompleteEvent(true, "指令流结束")) return;
                        continue;
                    }

                    if (++executed > maxOpsPerStep)
                    {
                        Log.Error($"事件 {Context.definition} 单帧执行指令超过 {maxOpsPerStep} 条，疑似 Jump 死循环，强制中止");
                        Finish(false, "疑似死循环");
                        return;
                    }

                    ExecuteStage(stages[pc]);
                }
            }
            finally
            {
                stepping = false;
                // Batch consecutive camera and actor commands into a single load.
                audienceScript?.Present();
            }
        }

        /// <summary>
        /// 执行一条指令（具体实现在 EventRunnerOps.cs）。
        /// 执行前统一做禁用与异常兜底。
        /// </summary>
        /// <param name="stage">指令</param>
        void ExecuteStage(EventStage stage)
        {
            if (stage == null)
            {
                pc++;
                return;
            }

            // 被禁用的指令直接跳过（编辑器里临时屏蔽某几句台词用）
            if (stage.Disabled)
            {
                pc++;
                return;
            }

            // 默认推进：需要跳转的指令会在实现里改写 pc
            int before = pc;
            pc++;

            // 事件打开 DebugLog 时，每条指令执行前打一行（含指令序号与关键参数），
            // 执行后若 pc 不是"下一条"则再补一行跳转目标 —— 这样分支/跳转到哪一步一目了然
            bool debugLog = Context != null && Context.definition != null && Context.definition.DebugLog;
            if (debugLog)
            {
                int total = stages != null ? stages.Count : 0;
                Log.Info($"[事件调试] {Context.definition} 执行第 {before + 1}/{total} 条：{DescribeStage(stage)}");
            }

            try
            {
                RunOp(stage);
            }
            catch (Exception e)
            {
                Log.Error($"事件 {Context?.definition} 的指令 {stage.Op} 执行异常：{e}");
                if (Context != null) Abort("指令执行异常");
            }

            if (debugLog && Context != null)
            {
                int total = stages != null ? stages.Count : 0;
                if (pc != before + 1 && pc >= 0 && pc < total)
                    Log.Info($"[事件调试] {Context.definition} 跳转到第 {pc + 1} 条");
                else if (pc >= total)
                    Log.Info($"[事件调试] {Context.definition} 指令流结束（共 {total} 条）");
            }
        }

        /// <summary>
        /// 日志用的一句话指令描述：Op 名 + 关键参数（Label 名 / 跳转目标），
        /// 让"执行到第几条"不只是一串数字。
        /// </summary>
        /// <param name="stage">指令</param>
        /// <returns>描述文本</returns>
        static string DescribeStage(EventStage stage)
        {
            if (stage == null) return "（空指令）";

            switch (stage.Op)
            {
                case EventOpType.Label: return $"Label（{stage.GetString("Name")}）";
                case EventOpType.Jump: return $"Jump → {stage.GetString("Target")}";
                case EventOpType.Branch: return $"Branch（条件不成立则继续下一条）→ {stage.GetString("Target")}";
                case EventOpType.Choice: return "Choice（选择肢）";
                default: return stage.Op.ToString();
            }
        }

        #endregion

        #region 跳转与结束

        /// <summary>跳转到指定 Label</summary>
        /// <param name="labelName">Label 名</param>
        /// <returns>是否找到并跳转成功</returns>
        public bool JumpTo(string labelName)
        {
            if (string.IsNullOrEmpty(labelName))
            {
                Log.Warning($"事件 {Context?.definition} 的跳转指令没有指定目标 Label");
                return false;
            }

            if (labels != null && labels.TryGetValue(labelName, out int index))
            {
                pc = index;
                return true;
            }

            Log.Warning($"事件 {Context?.definition} 跳转失败：找不到 Label {labelName}");
            return false;
        }

        /// <summary>设置等待状态（供指令实现调用）</summary>
        /// <param name="value">是否等待</param>
        internal void SetWaiting(bool value)
        {
            waiting = value;
        }

        /// <summary>设置 Wait 指令的倒计时（供指令实现调用）</summary>
        /// <param name="seconds">秒数</param>
        internal void SetWaitTimer(float seconds)
        {
            // waiting 只能由外部回调解除。计时等待由 Update 递减，Step 自行检查 waitTimer。
            waitTimer = seconds;
        }

        /// <summary>追加一条结果情报</summary>
        /// <param name="text">消息文本</param>
        internal void AddResultMessage(string text)
        {
            if (!string.IsNullOrEmpty(text)) resultMessages.Add(text);
        }

        /// <summary>
        /// 结束播放并归还控制权。
        /// </summary>
        /// <param name="success">是否正常结束（false 表示中止，不计触发次数）</param>
        /// <param name="reason">中文原因（日志用）</param>
        public void Finish(bool success, string reason)
        {
            if (Context == null) return;

            EventDefinition definition = Context.definition;
            var callback = onFinished;

            Log.Info($"事件结束：{definition}（{(success ? "正常" : "中止")}，{reason}）");

            // 演出结束把镜头还给玩家（Camera 指令 Persist=true 时跳过）
            try { RestoreCameraState(); }
            catch (Exception e) { Log.Warning($"事件结束时恢复镜头失败：{e.Message}"); }

            ReleasePresentation();
            // 先清状态再回调：回调里可能立刻启动下一个事件
            Context = null;
            stages = null;
            pc = 0;
            waiting = false;
            waitTimer = 0f;
            aborted = false;
            onFinished = null;
            endingCountdown = 0f;
            skipPresentation = false;
            waitingDuel = false;
            waitingWindow = null;
            callStack.Clear();

            // 退出系统栈。
            // 用 Back(this) 而不是 Back()：Back() 弹的是栈顶，若此时栈顶是别人
            // （例如一个尚未关闭的选择肢系统），就会把别人弹掉而自己留在栈里，
            // 导致事件系统永远卡在"播放中"。Back(this) 精确移除自己。
            // 这里 Context 已置空，因此 OnDestroy 不会再做一次业务收尾。
            try { GameSystemManager.Instance.Back(this); }
            finally { callback?.Invoke(success); }
        }

        /// <summary>
        /// 中止播放（槽位失效、异常等）。
        /// 若当前在子事件里，只中止子事件并回到父事件，不牵连整场演出。
        /// </summary>
        /// <param name="reason">中文原因</param>
        public void Abort(string reason)
        {
            if (Context != null && callStack.Count > 0)
            {
                Log.Warning($"子事件 {Context.definition} 中止（{reason}），返回上级事件继续");
                ReturnToCaller(false);
                return;
            }

            aborted = true;
            Finish(false, reason);
        }

        /// <summary>
        /// 离开系统栈时的收尾。
        /// 走到这里说明是被外部（读档 / 回主菜单 / 强制弹出）摘掉的，
        /// 必须自己把状态清干净并把控制权还回去，否则事件系统会永远卡在"播放中"。
        /// </summary>
        public override void OnDestroy()
        {
            if (Context != null)
            {
                Log.Warning($"事件 {Context.definition} 被外部中断（可能是读档或回主菜单）");

                var callback = onFinished;
                ReleasePresentation();
                Context = null;
                stages = null;
                pc = 0;
                waiting = false;
                waitTimer = 0f;
                aborted = false;
                onFinished = null;
                endingCountdown = 0f;
                skipPresentation = false;
                waitingDuel = false;
                waitingWindow = null;
                callStack.Clear();

                callback?.Invoke(false);
            }
        }

        /// <summary>清空运行期状态（读档 / 回主菜单时由 ScenarioEventManager 调用）</summary>
        public override void Clear()
        {
            ReleasePresentation();
            Context = null;
            stages = null;
            pc = 0;
            waiting = false;
            waitTimer = 0f;
            aborted = false;
            onFinished = null;
            endingCountdown = 0f;
            skipPresentation = false;
            waitingDuel = false;
            waitingWindow = null;
            callStack.Clear();
            resultMessages.Clear();
            labels?.Clear();
        }

        #endregion
    }
}
