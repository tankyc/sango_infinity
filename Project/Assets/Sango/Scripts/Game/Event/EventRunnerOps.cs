/*
 * 文件名：EventRunnerOps.cs
 * 描述：事件执行器的指令实现（EventRunner 的 partial 部分）
 * 创建日期：2026-09-26
 * 最后修改：2026-09-26
 *
 * 分工：EventRunner.cs 管状态机（推进 / 等待 / 结束），本文件管"每条指令到底做什么"。
 * 拆开是因为指令集会长期膨胀（设计里规划到 27 条），混在状态机里会越来越难读。
 *
 * 指令分两类：
 *   · 已实现（Phase 1）：Talk / TalkWindow / Choice / Effect / Label / Jump / Branch /
 *     SetVar / SetFlag / Message / Wait / End / SkipAll / Parallel / Schedule / Duel / DebateFake /
 *     Picture / PictureClose / QuitScenario
 *   · Phase 2 演出增强：Bgm / Se / Voice / Camera / Window（复用 AudioManager / MapRender / Window）
 *   · Phase 2 流程增强：CallEvent（内联调用子事件，见 EventRunner.CallSubEvent）
 *   · 场景、图文、人物特写和音频句柄见 EventPresentation.cs。
 */

using Newtonsoft.Json.Linq;
using Sango.Core.Duel;
using Sango.UI;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

// 别名：Sango.Core.Event 是 Sango.Core 的子命名空间，直接写 Player 会被名字查找
// 解析成子命名空间 Sango.Core.Player（CS0118，与 Duel 那次是同一类坑）。
using PlayerSystem = Sango.Core.Player.Player;

namespace Sango.Core.Event
{
    public partial class EventRunner
    {
        /// <summary>是否已进入"跳过演出"状态（SkipAll 之后只跑效果，不再弹任何 UI）</summary>
        bool skipPresentation;

        /// <summary>
        /// 现在还能不能开演出窗口。
        ///
        /// 退出 Play 模式 / 切场景时，UI 根会被销毁，而 {EventRunner} 可能仍停在
        /// "等玩家点对话框"的状态上；此时任何一次开窗都会把新对象挂到正在销毁的 UIRoot 上。
        /// 因此进入"只结算、不演出"的降级模式：效果与流程照跑，UI 全部跳过。
        /// </summary>
        /// <returns>true = UI 可用</returns>
        internal static bool CanOpenUI()
        {
            Game game = Game.Instance;
            return game != null && game.UIRoot != null;
        }

        /// <summary>指令分派入口</summary>
        /// <param name="stage">指令</param>
        void RunOp(EventStage stage)
        {
            // UI 已不可用（场景销毁中）时切到静默模式。
            // 用 sticky 标记：一旦确认 UI 没了，后续指令不再反复检查，也不再尝试开窗。
            if (!skipPresentation && !CanOpenUI())
            {
                skipPresentation = true;
                ReleasePresentation();
                Log.Warning($"事件 {Context?.definition} 检测到 UI 已不可用（场景销毁中），后续演出改为静默结算");
            }

            switch (stage.Op)
            {
                case EventOpType.Talk: OpTalk(stage); break;
                case EventOpType.TalkWindow: OpTalkWindow(stage); break;
                case EventOpType.Choice: OpChoice(stage); break;
                case EventOpType.Effect: OpEffect(stage); break;
                case EventOpType.Label: OpLabel(stage); break;
                case EventOpType.Jump: OpJump(stage); break;
                case EventOpType.Branch: OpBranch(stage); break;
                case EventOpType.SetVar: OpSetVar(stage); break;
                case EventOpType.SetFlag: OpSetFlag(stage); break;
                case EventOpType.Message: OpMessage(stage); break;
                case EventOpType.Wait: OpWait(stage); break;
                case EventOpType.SkipAll: OpSkipAll(); break;
                case EventOpType.Parallel: OpParallel(stage); break;
                case EventOpType.Schedule: OpSchedule(stage); break;
                case EventOpType.Duel: OpDuel(stage); break;
                case EventOpType.DebateFake: OpDebateFake(stage); break;
                case EventOpType.SceneChange: OpSceneChange(stage); break;
                case EventOpType.Audience: OpAudience(stage); break;
                case EventOpType.Battle: OpBattle(stage); break;
                case EventOpType.FireEffect: OpFire(stage); break;
                case EventOpType.WeatherEffect: OpWeather(stage); break;
                case EventOpType.CloseUp:
                case EventOpType.InfoPanel:
                case EventOpType.Picture: OpPicture(stage); break;
                case EventOpType.PictureClose: OpPictureClose(); break;
                case EventOpType.QuitScenario: OpQuitScenario(stage); break;
                case EventOpType.Bgm: OpBgm(stage); break;
                case EventOpType.Se: OpSe(stage); break;
                case EventOpType.Voice: OpVoice(stage); break;
                case EventOpType.Camera: OpCamera(stage); break;
                case EventOpType.CallEvent: OpCallEvent(stage); break;
                case EventOpType.Window: OpWindow(stage); break;
                case EventOpType.End: CompleteEvent(true, "遇到 End 指令"); break;
                default: OpNotImplemented(stage); break;
            }
        }

        /// <summary>
        /// 把上下文的触发序号与事件 Id 同步进条件数据库。
        /// 每次求值条件前都要调——FireCountCompare / EventFired 依赖它们。
        /// </summary>
        void PrepareDatabase()
        {
            if (Context == null || Context.database == null) return;

            Context.database.fireCount = Context.fireCount;
            Context.database.eventId = Context.definition != null ? Context.definition.Id : 0;
        }

        /// <summary>求值一个条件树（已同步上下文数据）</summary>
        /// <param name="condition">条件树 JSON</param>
        /// <param name="defaultValue">条件为空时的返回值</param>
        /// <returns>是否成立</returns>
        bool EvalCondition(JObject condition, bool defaultValue)
        {
            if (condition == null) return defaultValue;

            PrepareDatabase();
            bool result = EventConditionEvaluator.Evaluate(condition, Context.database, out string reason);

            if (!result && !string.IsNullOrEmpty(reason))
                Log.Info($"事件 {Context.definition} 的条件未满足：{reason}");

            return result;
        }

        #region 台词

        /// <summary>台词（多句链路，走 GameDialog.OpenTalk 在同一个窗口里逐句显示）</summary>
        /// <param name="stage">指令</param>
        void OpTalk(EventStage stage)
        {
            if (skipPresentation) return;
            string slotKey = stage.GetString("Slot");
            Person speaker = Context.GetSlot<Person>(slotKey);

            List<GameDialog.TalkData> talks = BuildTalks(stage, speaker);

            // 没有台词就不占位，直接继续（OpenTalk 会同步回调，重入由 Step 锁兜住）
            if (talks.Count == 0)
            {
                Log.Warning($"事件 {Context.definition} 的 Talk 指令没有台词（Slot={slotKey}）");
                return;
            }

            GameDialog.DialogStyle style = ParseStyle(stage.GetString("Style"), GameDialog.DialogStyle.ClickPersonSay);

            SetWaiting(true);
            if (audienceScript != null)
            {
                audienceScript.Present();
                audienceScript.Bind(talks);
                GameDialog.Instance.OpenAudienceTalk(talks, OnPresentationDone, OnPresentationAbandoned);
                return;
            }
            GameDialog.Instance.OpenTalk(talks, OnPresentationDone, style, OnPresentationAbandoned);
        }

        /// <summary>旁白文本框</summary>
        /// <param name="stage">指令</param>
        void OpTalkWindow(EventStage stage)
        {
            if (skipPresentation) return;

            string text = EvalTextOf(stage.GetString("Text"));
            if (string.IsNullOrEmpty(text)) return;

            List<GameDialog.TalkData> talks = new List<GameDialog.TalkData>
            {
                new GameDialog.TalkData { text = text }
            };

            SetWaiting(true);
            // window_dialog5（ClickSay）：点击继续，不带"确定/取消"按钮。
            // 事件里的旁白/情报只是"告知"，给玩家一对无意义的选择按钮反而会让人犹豫。
            GameDialog.Instance.OpenTalk(talks, OnPresentationDone, GameDialog.DialogStyle.ClickSay, OnPresentationAbandoned);
        }

        /// <summary>把指令的 Lines 数组转成台词链，并替换占位符</summary>
        /// <param name="stage">指令</param>
        /// <param name="speaker">说话人（可为 null）</param>
        /// <returns>台词链</returns>
        internal List<GameDialog.TalkData> BuildTalks(EventStage stage, Person speaker)
        {
            List<GameDialog.TalkData> talks = new List<GameDialog.TalkData>();

            JArray lines = stage.GetArray("Lines");
            if (lines != null)
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    string raw = null;
                    if (lines[i] is JObject obj) raw = obj.Value<string>("Text");
                    else raw = lines[i].Value<string>();

                    if (string.IsNullOrEmpty(raw)) continue;

                    talks.Add(TalkLine(lines[i] as JObject, speaker, raw));
                }
            }
            else
            {
                // 兼容只写一句的简写
                string single = stage.GetString("Text");
                if (!string.IsNullOrEmpty(single))
                    talks.Add(TalkLine(stage.Params, speaker, single));
            }

            return talks;
        }

        /// <summary>演出环节（台词 / 选择肢）结束后的统一续跑回调</summary>
        void OnPresentationDone()
        {
            if (Context == null) return;
            SetWaiting(false);
            Step();
        }

        void OnPresentationAbandoned()
        {
            if (Context != null) Abort("对话未能完成");
        }

        /// <summary>解析对话框风格</summary>
        /// <param name="name">风格名</param>
        /// <param name="fallback">缺省风格</param>
        /// <returns>对话框风格</returns>
        static GameDialog.DialogStyle ParseStyle(string name, GameDialog.DialogStyle fallback)
        {
            if (string.IsNullOrEmpty(name)) return fallback;
            return Enum.TryParse(name, out GameDialog.DialogStyle style) ? style : fallback;
        }

        /// <summary>替换文本里的占位符</summary>
        /// <param name="raw">原始文本</param>
        /// <returns>替换后的文本</returns>
        string EvalTextOf(string raw)
        {
            return EventValue.EvalText(raw, Context);
        }

        #endregion

        #region 选择肢与分支

        /// <summary>玩家选择肢</summary>
        /// <param name="stage">指令</param>
        void OpChoice(EventStage stage)
        {
            JArray options = stage.GetArray("Options");
            if (options == null || options.Count == 0)
            {
                Log.Warning($"事件 {Context.definition} 的 Choice 指令没有选项");
                return;
            }

            // 跳过演出时直接选第一项，保证分支仍然生效
            if (skipPresentation)
            {
                string firstNext = (options[0] as JObject)?.Value<string>("Next");
                if (!string.IsNullOrEmpty(firstNext)) JumpTo(firstNext);
                return;
            }

            List<PlayerChoice.ChoiceData> choices = new List<PlayerChoice.ChoiceData>(options.Count);

            for (int i = 0; i < options.Count; i++)
            {
                JObject option = options[i] as JObject;
                if (option == null) continue;

                // 闭包捕获：index 与 next 必须在循环体内取局部副本
                int index = i;
                string next = option.Value<string>("Next");
                string text = EvalTextOf(option.Value<string>("Text"));

                choices.Add(new PlayerChoice.ChoiceData
                {
                    lab = text,
                    call = () => OnChoicePicked(index, next)
                });
            }

            if (choices.Count == 0) return;

            PlayerChoice playerChoice = GameSystem.GetSystem<PlayerChoice>();
            if (playerChoice == null)
            {
                // 没有选择肢系统（例如无 UI 上下文）时降级为"选第一项"，不能把流程卡死
                Log.Warning($"事件 {Context.definition} 无法打开选择肢（PlayerChoice 系统不可用），自动选择第一项");
                OnChoicePicked(0, (options[0] as JObject)?.Value<string>("Next"));
                return;
            }

            SetWaiting(true);
            playerChoice.Start(choices.ToArray());
        }

        /// <summary>玩家选完之后</summary>
        /// <param name="index">选项序号</param>
        /// <param name="next">选项指向的 Label</param>
        void OnChoicePicked(int index, string next)
        {
            if (Context == null) return;

            Context.chosenOptionIndex = index;
            SetWaiting(false);

            if (!string.IsNullOrEmpty(next)) JumpTo(next);
            Step();
        }

        /// <summary>Label：只作为跳转目标，本身不做事</summary>
        /// <param name="stage">指令</param>
        void OpLabel(EventStage stage)
        {
            // Label 在 BuildLabelIndex 里已建好索引，执行到它直接跳过
        }

        /// <summary>无条件跳转</summary>
        /// <param name="stage">指令</param>
        void OpJump(EventStage stage)
        {
            JumpTo(stage.GetString("Target"));
        }

        /// <summary>
        /// 内联调用另一个事件（子流程）。
        ///
        /// 参数：
        ///   EventId = 目标事件 Id
        ///
        /// 语义：
        ///   · 当前事件暂停，子事件从第一条指令开始播；
        ///   · 子事件 End（或播到末尾）后，回到本指令的**下一条**继续；
        ///   · 两边的槽位 / 私有变量互相独立，要共享状态请用 SetFlag（全局旗标）；
        ///   · 子事件条件不满足、槽位绑定失败、或嵌套超过 8 层时，本指令退化为"跳过"，
        ///     父事件照常继续——与其它指令的失败兜底保持一致。
        /// </summary>
        /// <param name="stage">指令</param>
        void OpCallEvent(EventStage stage)
        {
            int eventId = stage.GetInt("EventId");
            if (eventId <= 0)
            {
                Log.Warning($"事件 {Context.definition} 的 CallEvent 指令没有指定 EventId");
                return;
            }

            CallSubEvent(eventId);
        }

        /// <summary>条件跳转</summary>
        /// <param name="stage">指令</param>
        void OpBranch(EventStage stage)
        {
            bool met = EvalCondition(stage.GetObject("Conditions"), false);

            if (met)
            {
                string target = stage.GetString("Target");
                if (!string.IsNullOrEmpty(target)) JumpTo(target);
                return;
            }

            // 条件不成立时的可选跳转
            string elseTarget = stage.GetString("Else");
            if (!string.IsNullOrEmpty(elseTarget)) JumpTo(elseTarget);
        }

        #endregion

        #region 效果与变量

        /// <summary>
        /// 事件效果节点的解析缓存（<see cref="JObject"/> → <see cref="EventEffectNode"/>）。
        ///
        /// 【为什么需要】事件定义里的 JObject 是事件库长期持有的**同一个引用**，内容整局不变。
        /// 原先 <see cref="OpEffect"/> 每执行一次都要 <c>obj.ToObject&lt;EventEffectNode&gt;()</c>，
        /// 走完整反射 + 反序列化。Profiler 实测（AI 回合 / 招募触发的等级提升事件）：
        /// <c>EventRunner.OpEffect</c> 占总耗时 20.9%（84ms）、GC 1.3MB，
        /// 其中几乎全部落在 <c>JToken.ToObject</c> 上。
        ///
        /// 【为什么用 ConditionalWeakTable 而不是 Dictionary】事件库重载（切剧本 / 重读 mod）
        /// 会换一批 JObject，弱表让旧条目随 JObject 一起被回收，不会把废弃事件的定义长期留在内存。
        ///
        /// 【安全前提】缓存的 <see cref="EventEffectNode"/> 只作只读模板使用
        /// （仅读取 Condition / Type 等字段，再交给 <see cref="EventEffectBase.Create"/>），
        /// 运行期状态一律存在 <see cref="EventContext"/> 里，因此多实例共享无副作用。
        /// </summary>
        static readonly ConditionalWeakTable<JObject, EventEffectNode> effectNodeCache =
            new ConditionalWeakTable<JObject, EventEffectNode>();

        /// <summary>
        /// 取效果节点的解析结果：命中缓存直接返回，否则解析后写入缓存。
        /// 解析异常由调用方捕获（保持原有的"单个效果失败不中断整组"语义）。
        /// </summary>
        /// <param name="obj">效果节点 JSON</param>
        /// <returns>解析结果；解析失败时为 null</returns>
        static EventEffectNode ParseEffectNode(JObject obj)
        {
            EventEffectNode node;
            if (effectNodeCache.TryGetValue(obj, out node))
                return node;

            node = obj.ToObject<EventEffectNode>();
            if (node != null)
                effectNodeCache.Add(obj, node);
            return node;
        }

        /// <summary>效果组</summary>
        /// <param name="stage">指令</param>
        void OpEffect(EventStage stage)
        {
            JArray effects = stage.GetArray("Effects");
            if (effects == null || effects.Count == 0) return;

            for (int i = 0; i < effects.Count; i++)
            {
                JObject obj = effects[i] as JObject;
                if (obj == null) continue;

                EventEffectNode node;
                try
                {
                    // 走缓存：同一个效果节点在整局里只会被反射反序列化一次
                    node = ParseEffectNode(obj);
                }
                catch (Exception e)
                {
                    Log.Error($"事件 {Context.definition} 解析效果节点失败（已跳过）：{e.Message}");
                    continue;
                }

                if (node == null) continue;

                // 局部生效条件：不满足则跳过本效果，其余效果继续
                if (node.Condition != null && !EvalCondition(node.Condition, true))
                    continue;

                EventEffectBase effect = EventEffectBase.Create(node);
                if (effect == null) continue;

                try
                {
                    effect.Execute(Context);
                }
                catch (Exception e)
                {
                    Log.Error($"事件 {Context.definition} 执行效果 {node.Type} 异常（已跳过）：{e.Message}");
                }
            }
        }

        /// <summary>事件私有变量运算</summary>
        /// <param name="stage">指令</param>
        void OpSetVar(EventStage stage)
        {
            string varName = stage.GetString("Var");
            if (string.IsNullOrEmpty(varName)) return;

            int value = EventValue.EvalInt(stage.Params?["Value"], Context);
            string op = stage.GetString("Op", "Set");

            int result;
            switch (op)
            {
                case "Add": result = Context.GetVar(varName) + value; break;
                case "Sub": result = Context.GetVar(varName) - value; break;
                default: result = value; break;
            }

            Context.SetVar(varName, result);
        }

        /// <summary>事件旗标（默认全局，跨事件可读、进存档）</summary>
        /// <param name="stage">指令</param>
        void OpSetFlag(EventStage stage)
        {
            string flag = stage.GetString("Flag");
            if (string.IsNullOrEmpty(flag)) return;

            bool value = stage.GetBool("Value", true);
            if (stage.GetString("Scope") == "Event") Context.state?.SetFlag(flag, value);
            else Context.SetGlobalFlag(flag, value);
        }

        /// <summary>结果情报消息</summary>
        /// <param name="stage">指令</param>
        void OpMessage(EventStage stage)
        {
            string text = EvalTextOf(stage.GetString("Text"));
            if (string.IsNullOrEmpty(text)) return;

            AddResultMessage(text);
            Log.Info($"事件情报：{text}");

            // 一期直接走对话框展示；Phase 3 改为"情报面板"窗口
            if (skipPresentation) return;

            List<GameDialog.TalkData> talks = new List<GameDialog.TalkData>
            {
                new GameDialog.TalkData { text = text }
            };

            SetWaiting(true);
            // window_dialog5（ClickSay）：点击继续，不带"确定/取消"按钮。
            // 事件里的旁白/情报只是"告知"，给玩家一对无意义的选择按钮反而会让人犹豫。
            GameDialog.Instance.OpenTalk(talks, OnPresentationDone, GameDialog.DialogStyle.ClickSay, OnPresentationAbandoned);
        }

        #endregion

        #region 流程控制

        /// <summary>等待</summary>
        /// <param name="stage">指令</param>
        void OpWait(EventStage stage)
        {
            if (skipPresentation) return;

            float seconds = stage.Params != null && stage.Params["Seconds"] != null
                ? stage.Params.Value<float>("Seconds")
                : 0f;

            if (seconds > 0f) SetWaitTimer(seconds);
        }

        /// <summary>
        /// 跳过剩余演出，只结算效果。
        /// 语义：之后的台词 / 选择肢 / 等待全部跳过（选择肢取第一项），
        /// 但 Effect / SetFlag / Branch / Jump 照常执行——否则"跳过"会把剧情效果一起吞掉。
        /// </summary>
        void OpSkipAll()
        {
            skipPresentation = true;
            ReleasePresentation();
            Log.Info($"事件 {Context.definition} 进入跳过演出模式");
        }

        // 三种同步指令只读取参数，不持有 stage。直接借用参数树，避免首次播放也要逐条反序列化。
        // 只识别标准字段组合，其他写法（大小写、类型转换等）仍走原有 Json.NET 路径。
        static EventStage ReadParallelStage(JObject obj, EventStage scratch)
        {
            JToken disabled = obj["Disabled"];
            int fields = disabled == null ? 2 : 3;
            if ((disabled != null && disabled.Type != JTokenType.Boolean) ||
                !(obj["Params"] is JObject parameters) || !(obj["Op"] is JValue op) ||
                (obj.Count != fields && !(obj.Count == fields + 1 && obj["Comment"] is JValue)))
                return obj.ToObject<EventStage>();

            switch (op.Value)
            {
                case int number: scratch.Op = (EventOpType)number; break;
                case long number when number >= int.MinValue && number <= int.MaxValue:
                    scratch.Op = (EventOpType)number;
                    break;
                case nameof(EventOpType.SetVar): scratch.Op = EventOpType.SetVar; break;
                case nameof(EventOpType.SetFlag): scratch.Op = EventOpType.SetFlag; break;
                case nameof(EventOpType.Effect): scratch.Op = EventOpType.Effect; break;
                default: return obj.ToObject<EventStage>();
            }
            scratch.Disabled = disabled != null && (bool)disabled;
            scratch.Params = parameters;
            return scratch;
        }

        /// <summary>
        /// 并行执行一组指令。
        /// 同帧启动无等待的镜头、音频、背景和效果。等待、窗口和跳转仍交给主序列。
        /// </summary>
        /// <param name="stage">指令</param>
        void OpParallel(EventStage stage)
        {
            JArray ops = stage.GetArray("Ops");
            if (ops == null || ops.Count == 0) return;

            var scratch = new EventStage();
            for (int i = 0; i < ops.Count; i++)
            {
                if (!(ops[i] is JObject obj)) continue;
                EventStage sub;
                try { sub = ReadParallelStage(obj, scratch); }
                catch (Exception e)
                {
                    Log.Error($"事件 {Context.definition} 解析 Parallel 子指令失败：{e.Message}");
                    continue;
                }
                if (sub != null && !sub.Disabled) RunOpIfSynchronous(sub);
            }
        }

        /// <summary>并行子指令不能改变当前等待或跳转位置。</summary>
        /// <param name="stage">子指令</param>
        void RunOpIfSynchronous(EventStage stage)
        {
            switch (stage.Op)
            {
                case EventOpType.Effect:
                case EventOpType.SetVar:
                case EventOpType.SetFlag:
                case EventOpType.Bgm:
                case EventOpType.Se:
                case EventOpType.Voice:
                case EventOpType.Camera:
                case EventOpType.SceneChange:
                case EventOpType.Audience:
                case EventOpType.WeatherEffect:
                    RunOp(stage);
                    break;
                default:
                    Log.Warning($"事件 {Context.definition} 的 Parallel 不支持 {stage.Op}");
                    break;
            }
        }

        /// <summary>
        /// 登记定时待办（跨回合事件链）。
        /// 槽位以"类型 + Id"的形式随待办项保存，下一回合重新解析，避免持有失效引用。
        /// </summary>
        /// <param name="stage">指令</param>
        void OpSchedule(EventStage stage)
        {
            int targetEventId = stage.GetInt("EventId");
            if (targetEventId <= 0)
            {
                Log.Warning($"事件 {Context.definition} 的 Schedule 指令没有指定合法的 EventId");
                return;
            }

            ScenarioEventManager manager = ScenarioEventManager.Instance;
            if (manager == null) return;

            int delayTurns = stage.GetInt("DelayTurns");
            int chainId = Context.definition.Chain != null ? Context.definition.Chain.ChainId : 0;
            int stage2 = Context.definition.Chain != null ? Context.definition.Chain.Stage : 0;

            // CancelIf 条件原样存成 JSON 文本，跨回合后再求值
            JObject cancelIf = stage.GetObject("CancelIf");
            string cancelJson = cancelIf != null ? cancelIf.ToString(Newtonsoft.Json.Formatting.None) : null;

            manager.Schedule(targetEventId, delayTurns, chainId, stage2,
                Context.boundSlots, cancelJson, Context.definition.Id);
        }

        #endregion

        #region 单挑与舌战

        /// <summary>
        /// 强制发起事件单挑（三英战吕布）。
        /// 3 打 1 不靠本指令实现——把关羽张飞设为刘备部队的副将，
        /// "刘备部队 vs 吕布部队"在数据层天然就是 3v1（这与三国志系列的实际设计一致）。
        /// </summary>
        /// <param name="stage">指令</param>
        void OpDuel(EventStage stage)
        {
            Troop challenger = Context.GetSlot<Troop>(stage.GetString("ChallengerSlot"));
            Troop challenged = Context.GetSlot<Troop>(stage.GetString("ChallengedSlot"));

            if (challenger == null || challenged == null)
            {
                Log.Warning($"事件 {Context.definition} 的 Duel 指令槽位未绑定（挑战方={challenger != null}，应战方={challenged != null}），跳过单挑");
                return;
            }

            if (skipPresentation)
            {
                // 跳过演出时不打单挑，但要把强制结果结算掉，保证剧情状态一致
                Log.Info($"事件 {Context.definition} 跳过演出，单挑不执行（强制结果在条件中自行处理）");
                return;
            }

            DuelChallengeFlow.RequestOptions options = new DuelChallengeFlow.RequestOptions
            {
                forceAccept = stage.GetBool("ForceAccept", true),
                forceView = stage.GetBool("ForceView", true),
                skipLines = stage.GetBool("SkipLines", true),
                duelType = stage.GetBool("AsEvent", true) ? DuelType.DuelType_Event : DuelType.DuelType_2,
                outcome = BuildDuelOutcome(stage),
            };

            if (DuelChallengeFlow.Request(challenger, challenged, DuelChallengeFlow.Source.GameEvent, options))
            {
                SetWaitingDuel();
            }
            else
            {
                Log.Warning($"事件 {Context.definition} 的单挑请求被拒（部队已灭 / 已在单挑中），继续后续指令");
            }
        }

        /// <summary>从指令参数构造单挑结果覆盖</summary>
        /// <param name="stage">指令</param>
        /// <returns>结果覆盖；未指定返回 null</returns>
        static DuelOutcomeOverride BuildDuelOutcome(EventStage stage)
        {
            JObject raw = stage.GetObject("Outcome");
            if (raw == null) return null;

            DuelOutcomeOverride outcome = new DuelOutcomeOverride
            {
                winnerTeam = raw.Value<int?>("WinnerTeam") ?? -1,
                ignoreGovernorImmunity = raw.Value<bool?>("IgnoreGovernorImmunity") ?? false,
                ignoreForceKind = raw.Value<bool?>("IgnoreForceKind") ?? false,
            };

            // 结局名兼容两种写法：枚举全名 DuelCharaResult_Escaped 与简写 Escaped。
            // 简写更好写（策划手写 JSON 时不必记前缀），因此两种都收。
            string loserResult = raw.Value<string>("LoserResult");
            if (!string.IsNullOrEmpty(loserResult))
            {
                if (!Enum.TryParse(loserResult, out DuelCharaResult parsed)
                    && !Enum.TryParse("DuelCharaResult_" + loserResult, out parsed))
                {
                    Log.Warning($"单挑结果覆盖的 LoserResult \"{loserResult}\" 无法识别（可选值：Dead 战死 / Captured 被俘 / Escaped 逃脱），该项已被忽略");
                }
                else
                {
                    outcome.loserResult = parsed;
                }
            }

            return outcome.IsSpecified ? outcome : null;
        }

        /// <summary>
        /// 伪舌战：台词链 + 直接结算。
        /// 真实舌战界面未完成（DebateChallengeFlow.ForceNoView == true），
        /// 因此"舌战群儒""骂死王朗"一期只能靠台词表现，胜负由事件自己用效果表达。
        /// </summary>
        /// <param name="stage">指令</param>
        void OpDebateFake(EventStage stage)
        {
            if (skipPresentation) return;

            List<GameDialog.TalkData> talks = BuildTalks(stage, null);
            if (talks.Count == 0) return;

            SetWaiting(true);
            GameDialog.Instance.OpenTalk(talks, OnPresentationDone, GameDialog.DialogStyle.ClickPersonSay, OnPresentationAbandoned);
        }

        #endregion

        #region 图文演出

        /// <summary>
        /// 图文演出：铺满屏幕显示一张 CG（或序列帧动图）+ 文字，**等玩家点击关闭后才继续**。
        ///
        /// 参数：`Image`（资源名，可省扩展名）／`Title`／`Text`（支持 {:槽位Key} 占位符）
        ///       ／`MinSeconds`（最少展示秒数，0 = 用入场动画时长）／`PauseBgm`。
        ///
        /// 窗口实例复用与"关不掉就卡死"这两个坑都由 <see cref="UIEventPicture"/> 内部处理：
        /// 缺图只降级为"只显示文字"，参数缺失则放开关闭权限。
        /// </summary>
        /// <param name="stage">指令</param>
        void OpPicture(EventStage stage)
        {
            if (skipPresentation) return;

            EventPictureArgs args = new EventPictureArgs
            {
                Image = stage.GetString("Image"),
                EvePicture = stage.GetInt("EvePicture", -1),
                Title = EvalTextOf(stage.GetString("Title")),
                Text = EvalTextOf(stage.GetString("Text")),
                MinSeconds = stage.Params != null && stage.Params["MinSeconds"] != null
                    ? stage.Params.Value<float>("MinSeconds")
                    : 0f,
                PauseBgm = stage.GetBool("PauseBgm", false),
            };

            if (stage.Op == EventOpType.CloseUp)
            {
                Person person = Context.GetSlot<Person>(stage.GetString("Slot"));
                if (person != null)
                {
                    args.Portrait = GameRenderHelper.LoadHeadIcon(person.headIconID, 1);
                    args.Title ??= person.Name;
                }
            }
            if (stage.Op == EventOpType.InfoPanel && stage.GetArray("Rows") is JArray rows)
            {
                var lines = new List<string>();
                foreach (var row in rows)
                    if (row.Type == JTokenType.String) lines.Add(EvalTextOf((string)row));
                args.Text = string.Join("\n", lines);
            }

            if (string.IsNullOrEmpty(args.Image) && args.Portrait == null && args.EvePicture < 0
                && string.IsNullOrEmpty(args.Title)
                && string.IsNullOrEmpty(args.Text))
            {
                Log.Warning($"事件 {Context.definition} 的 Picture 指令既没有图也没有文字，已跳过");
                return;
            }

            Window.WindowInterface win = Window.Instance.Open(UIEventPicture.WindowName, args);
            if (win == null || !win.HasValid())
            {
                if (!string.IsNullOrEmpty(args.Text) || !string.IsNullOrEmpty(args.Title))
                {
                    SetWaiting(true);
                    GameDialog.Instance.OpenTalk(new List<GameDialog.TalkData>
                    {
                        new GameDialog.TalkData { text = $"{args.Title}\n{args.Text}".Trim() }
                    }, OnPresentationDone, GameDialog.DialogStyle.ClickSay, OnPresentationAbandoned);
                    return;
                }
                Log.Warning($"事件 {Context.definition} 的图文窗口打开失败（缺 {UIEventPicture.WindowName} 预制件？），已跳过");
                return;
            }

            activePicture = win.ugui_instance as UIEventPicture;
            if (activePicture != null && !activePicture.HasContent)
            {
                activePicture.Close();
                activePicture = null;
                return;
            }
            if (stage.Params?["EveSeId"] != null) OpSe(stage);
            if (stage.Params?["EveCutIn"] != null)
                San11.San11Sound.Play(San11.San11Sound.EventCutIn(stage.GetInt("EveCutIn", -1)));
            waitingWindow = new UGUIWindow.OpenSession(win.ugui_instance);
            SetWaiting(true);
        }

        /// <summary>
        /// 提前收掉图文窗口。
        /// 正常情况由玩家点击关闭；这条用于分支里"演到一半强制收场"。
        /// </summary>
        void OpPictureClose()
        {
            if (skipPresentation) return;
            waitingWindow = null;
            activePicture = null;
            Window.Instance.Close(UIEventPicture.WindowName);
            SetWaiting(false);
        }

        #endregion

        #region 退出剧本

        /// <summary>
        /// 结局界面的默认展示时长（秒）。
        ///
        /// 统一天下后主循环已被 <c>Scenario.OnGamePause()</c> 停住，若直接跳回开始页面，
        /// 玩家会感觉"刚赢一下就黑屏了"。先给一段结局画面作为收尾。
        /// </summary>
        const float DefaultEndingSeconds = 5f;

        /// <summary>本次确认框使用的结局界面时长（由指令的 EndingSeconds 参数决定）</summary>
        float endingDuration = DefaultEndingSeconds;

        /// <summary>
        /// 剧本终局只展示一条点击继续的通知，随后播放结局并返回开始页面。
        /// </summary>
        /// <param name="stage">指令</param>
        void OpQuitScenario(EventStage stage)
        {
            if (skipPresentation)
            {
                // UI 已不可用（场景销毁中 / 退出 Play 模式）：没有可确认的对象，直接放行
                Log.Info($"事件 {Context.definition} 的退出剧本指令因 UI 不可用被跳过");
                return;
            }

            endingDuration = DefaultEndingSeconds;
            if (stage.Params != null && stage.Params["EndingSeconds"] != null)
                endingDuration = stage.Params.Value<float>("EndingSeconds");
            if (endingDuration <= 0f) endingDuration = DefaultEndingSeconds;

            string text = EvalTextOf(stage.GetString("Text"));
            if (string.IsNullOrEmpty(text))
                text = "本剧本已结束。点击查看结局，随后返回开始页面。";

            SetWaiting(true);
            GameDialog.Instance.OpenWithCleanup(GameDialog.DialogStyle.ClickSay, text,
                PlayEndingAndQuit, PlayEndingAndQuit, null, () => Abort("终局通知被关闭"));
        }

        /// <summary>
        /// 打开结局界面并开始倒计时。倒计时由 <see cref="EventRunner.Update"/> 每帧驱动，
        /// 归零后调用 <see cref="FinishEndingAndReturnToTitle"/>。
        ///
        /// 注意事件在这里**先不结束**：它要继续挂在系统栈上，Update 才会被调用。
        /// window_ending 本身只是个静态画面（prefab 上没有脚本），不需要它自己回掉。
        /// </summary>
        void PlayEndingAndQuit()
        {
            if (Context == null) return;
            if (endingCountdown > 0f) return;   // 防重入：窗口关闭回调可能来两次

            Window.Instance.Open("window_ending");

            endingCountdown = endingDuration;
            SetWaiting(true);

            Log.Info($"剧本结局：展示 window_ending {endingCountdown:F1} 秒后返回开始页面");
        }

        /// <summary>结局界面展示完毕：收窗、结束事件、返回开始页面</summary>
        void FinishEndingAndReturnToTitle()
        {
            endingCountdown = 0f;

            Window.Instance.Close("window_ending");

            // 先主动结束事件再走回收链路：
            // 回收链路里的 GameSystemManager.Done() 会把本系统出栈并触发 OnDestroy，
            // 那时 Context 还在就会走"被外部中断"分支、打一条误导性的警告日志；
            // 这里先把事件正常收尾，OnDestroy 便无事可做。
            Finish(true, "结局界面播放完毕，返回开始页面");

            PlayerSystem player = GameSystem.GetSystem<PlayerSystem>();
            if (player == null)
            {
                Log.Error("退出剧本失败：Player 系统不可用，无法返回开始页面");
                return;
            }

            player.QuitToMainMenu();
        }

        #endregion

        #region 音频与镜头演出

        /// <summary>
        /// 背景音乐。
        ///
        /// 参数：
        ///   Action  = Play（默认）/ Stop / Pause / Resume
        ///   Audio   = 音频资源名（走 AudioManager，与 BGM 资源同名）
        ///   MediaId = GameMedia 里的音频 Id（与 Audio 二选一，仅 Play 用）
        ///   Loop    = 是否循环（默认 true）
        ///   Fade    = 淡入淡出秒数（0 = 立即切换）
        /// </summary>
        /// <param name="stage">指令</param>
        void OpBgm(EventStage stage)
        {
            if (skipPresentation) return;
            Sango.Manager.AudioManager audio = Sango.Manager.AudioManager.Instance;
            if (audio == null) return;

            string action = stage.GetString("Action", "Play");
            switch (action)
            {
                case "Stop":
                    if (eventMusic) { audio.EndEventMusic(); eventMusic = false; }
                    else audio.StopBgm();
                    return;
                case "Pause": audio.PauseBgm(); return;
                case "Resume": audio.ResumeBgm(); return;
            }

            if (stage.Params?["EveBgmId"] != null) { PlayEventTrack(stage); return; }
            bool loop = stage.GetBool("Loop", true);
            float fade = stage.Params != null && stage.Params["Fade"] != null
                ? stage.Params.Value<float>("Fade")
                : 0f;

            string res = stage.GetString("Audio");
            if (!string.IsNullOrEmpty(res))
            {
                if (fade > 0f) audio.SwitchBgmWithFade(res, loop, fade);
                else audio.SwitchBgm(res, loop);
                return;
            }

            // 兼容按媒体 Id 配乐：GameMedia 内部把 Id 映射成资源名
            int mediaId = stage.GetInt("MediaId");
            if (mediaId > 0) GameMedia.Instance.PlayBgm(mediaId, loop);
            else Log.Warning($"事件 {Context.definition} 的 Bgm 指令既没有 Audio 也没有 MediaId");
        }

        /// <summary>
        /// 播放一次音效（不等待播放结束）。
        /// 音量默认 1。
        /// </summary>
        /// <param name="stage">指令</param>
        void OpSe(EventStage stage)
        {
            if (skipPresentation) return;
            if (stage.GetBool("Loop") || stage.GetString("Action") == "Stop")
            {
                ChangeLoop(stage);
                return;
            }
            float volume = CueVolume(stage.Params);
            if (volume <= 0) return;

            string res = stage.GetString("Audio");
            if (!string.IsNullOrEmpty(res))
            {
                Sango.Core.San11.San11Sound.PlayResource(res, volume);
                return;
            }

            if (stage.Params?["SeId"] != null || stage.Params?["EveSeId"] != null)
            {
                int id = stage.Params["SeId"] != null ? stage.GetInt("SeId", -1)
                    : Sango.Core.San11.San11Sound.FromEventCode(stage.GetInt("EveSeId", -1));
                if (Sango.Core.San11.San11Sound.Resource(id) == null)
                    Log.Warning($"事件 {Context.definition} 的原版音效 SeId {id} 不存在");
                else
                    Sango.Core.San11.San11Sound.PlayOriginal(id, volume);
                return;
            }

            int mediaId = stage.GetInt("MediaId");
            if (mediaId > 0) GameMedia.Instance.PlaySfx(mediaId, volume);
            else Log.Warning($"事件 {Context.definition} 的 Se 指令缺少 Audio、SeId、EveSeId 或 MediaId");
        }

        /// <summary>
        /// 播放一句人物语音（不阻塞流程，正常应与台词同时使用）。
        /// 参数：Audio（语音资源名）、Volume（0~1，默认 1）。
        /// </summary>
        /// <param name="stage">指令</param>
        void OpVoice(EventStage stage)
        {
            if (skipPresentation) return;
            string res = stage.GetString("Audio");
            if (string.IsNullOrEmpty(res))
            {
                Log.Warning($"事件 {Context.definition} 的 Voice 指令没有指定 Audio");
                return;
            }

            Sango.Manager.AudioManager.Instance.PlayVoice(res, CueVolume(stage.Params));
        }

        /// <summary>
        /// 镜头演出：把镜头平滑推到某个格子。
        ///
        /// 参数：
        ///   Slot     = 聚焦对象槽位（Cell / 部队 / 城池 / 建筑 / 武将所在城）
        ///   X / Y    = 没有槽位时直接指定格子坐标
        ///   Seconds  = 移动耗时（默认 0.6 秒）
        ///   Distance = 推近后的镜头距离（&lt;=0 表示不改）
        ///   Persist  = 事件结束后是否保留这个镜头（默认 false，结束后自动还原）
        /// </summary>
        /// <param name="stage">指令</param>
        void OpCamera(EventStage stage)
        {
            if (skipPresentation) return;

            Sango.Render.MapRender map = Sango.Render.MapRender.Instance;
            if (map == null || map.mapCamera == null) return;   // 无地图环境（调试）直接跳过

            if (stage.GetBool("Persist", false)) cameraPersist = true;

            UnityEngine.Vector3 target;
            if (!TryResolveCameraTarget(stage, out target))
            {
                Log.Warning($"事件 {Context.definition} 的 Camera 指令找不到聚焦目标（Slot 未绑定，或 X/Y 无效）");
                return;
            }

            float seconds = stage.Params != null && stage.Params["Seconds"] != null
                ? stage.Params.Value<float>("Seconds")
                : 0.6f;

            map.MoveCameraTo(target, seconds);

            float distance = stage.Params != null && stage.Params["Distance"] != null
                ? stage.Params.Value<float>("Distance")
                : 0f;
            if (distance > 0f) map.mapCamera.distance = distance;
        }

        /// <summary>解析 Camera 指令的聚焦点（世界坐标）</summary>
        /// <param name="stage">指令</param>
        /// <param name="target">输出：世界坐标</param>
        /// <returns>是否解析成功</returns>
        bool TryResolveCameraTarget(EventStage stage, out UnityEngine.Vector3 target)
        {
            target = UnityEngine.Vector3.zero;

            // 1) 槽位优先：格子 / 部队 / 城池 / 建筑 / 武将所在城
            string slotKey = stage.GetString("Slot");
            if (!string.IsNullOrEmpty(slotKey))
            {
                Cell cell = ResolveCellOfSlot(slotKey);
                if (cell == null) return false;
                target = cell.Position;
                return true;
            }

            // 2) 直接给格子坐标
            if (stage.Params == null || (stage.Params["X"] == null && stage.Params["Y"] == null)) return false;
            if (Scenario.Cur == null || Scenario.Cur.Map == null) return false;

            Cell byCoords = Scenario.Cur.Map.GetCell(stage.GetInt("X"), stage.GetInt("Y"));
            if (byCoords == null) return false;
            target = byCoords.Position;
            return true;
        }

        /// <summary>
        /// 取槽位对象所在的格子。
        /// 部队用所在格；城池 / 建筑用中心格；武将优先当前所在城。
        /// </summary>
        /// <param name="key">槽位 Key</param>
        /// <returns>格子；无法解析返回 null</returns>
        Cell ResolveCellOfSlot(string key)
        {
            Cell cellSlot = Context.GetCell(key);
            if (cellSlot != null) return cellSlot;

            SangoObject obj = Context.GetSlot(key);
            if (obj is Troop troop) return troop.cell;
            if (obj is City city) return city.CenterCell;
            if (obj is Building building) return building.CenterCell;
            if (obj is Person person)
            {
                if (person.CurrentCity != null) return person.CurrentCity.CenterCell;
                if (person.BelongCity != null) return person.BelongCity.CenterCell;
                return null;
            }
            return null;
        }

        /// <summary>
        /// 打开 / 关闭任意 UI 窗口。
        ///
        /// 参数：
        ///   Name  = 窗口名（如 window_city_info_panel）
        ///   Slot  = 可选，把槽位对象作为窗口的初始化参数（情报面板需要）
        ///   Close = true 表示关闭该窗口，其余参数忽略
        ///   Wait  = true 时等玩家关窗后才继续（窗口必须有可关闭的 UI，否则事件会卡住）
        /// </summary>
        /// <param name="stage">指令</param>
        void OpWindow(EventStage stage)
        {
            if (skipPresentation) return;

            string name = stage.GetString("Name");
            if (string.IsNullOrEmpty(name))
            {
                Log.Warning($"事件 {Context.definition} 的 Window 指令没有指定窗口名");
                return;
            }

            if (stage.GetBool("Close", false))
            {
                Window.Instance.Close(name);
                return;
            }

            object arg = null;
            string slotKey = stage.GetString("Slot");
            if (!string.IsNullOrEmpty(slotKey)) arg = Context.GetSlot(slotKey);

            Window.WindowInterface win = arg != null
                ? Window.Instance.Open(name, arg)
                : Window.Instance.Open(name);

            if (win == null || !win.HasValid())
            {
                Log.Warning($"事件 {Context.definition} 的 Window 指令打开 {name} 失败（未注册或缺预制件），已跳过");
                return;
            }

            if (stage.GetBool("Wait", false) && win.ugui_instance != null)
            {
                waitingWindow = new UGUIWindow.OpenSession(win.ugui_instance);
                SetWaiting(true);
            }
        }

        #endregion

        #region 未实现指令

        /// <summary>
        /// Phase 3 的演出指令：只记日志并跳过。
        /// 这样事件数据可以先写全（策划不必等表现层），流程也不会因缺指令而卡住。
        /// </summary>
        /// <param name="stage">指令</param>
        void OpNotImplemented(EventStage stage)
        {
            Log.Info($"事件 {Context.definition} 的指令 {stage.Op} 尚未实现（Phase 3 补），已跳过");
        }

        #endregion
    }
}
