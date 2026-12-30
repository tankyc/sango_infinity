/*
 * 文件名：DebateTrigger.cs
 * 描述：舌战的玩法触发点（对应单挑的 Game/Duel/DuelSkillTrigger.cs）
 *
 * 当前接了两处，都是"失败后按概率强制进入舌战"：
 *   1. 外交交涉失败 —— 订阅 DiplomacyActionBase.OnDiplomacyFailed（唯一带 DiplomacyActionBase 的失败事件，
 *      因此能拿到使者 action.Diplomat 与对方代表 action.Receiver.mGovernor）。
 *      按需求排除两类外交：宣战（DeclareWar）与送礼（SendGift）不触发。
 *   2. 招募(登用)失败 —— 由 Person.JobRecruitPerson 在失败分支调 OnRecruitFailed（该处没有现成事件，
 *      所以直接调这里的入口）。覆盖：玩家城池登庸、异城任务到达、搜索、人才府、AI 城池登用等普通登庸(PersonRecruitType.Normal)。
 *      【入口限定】破城招降(OnCityFall)与灭亡势力招降(OnForceFall)不触发舌战 ——
 *      该链在破城演出的 RenderEvent 里同步执行，舌战叠上去后 AI 不出牌会卡死演出（2026-10-15 修复）。
 *      【身份限制】按需求，登用失败触发舌战只对"在野武将"或"没有势力的俘虏"生效
 *      （见 CanRecruitFailTriggerDebate）；敌方/他势力在职武将、有势力的俘虏都不触发。
 *      未覆盖：AI 招降俘虏走 ForceAI.TryRecruitCaptive 的独立掷骰（要接的话在 ForceAI.cs 的失败分支补一行同样调用）。
 *
 * 两道闸门（缺一不可）：
 *   · 概率   ：剧本参数 debateChanceWhenDiplomacyFail / debateChanceWhenRecruitFail，0 = 关闭；
 *   · AI 开关：剧本参数 debateAllowAIVsAI，false 时纯 AI 之间不触发。
 * 触发频率只由概率决定，另无冷却（按决策）。
 *
 * 触发之后交给 DebateChallengeFlow 走"是否观战"的询问与真正的开局，本类不直接开舌战。
 * 开局前还会用 DebateConsequence 登记一条"待改判"：发起方（挑战方）辩胜时把发起行为改判为成功（A 方案）。
 */

using System.Collections.Generic;

namespace Sango.Core.Debate
{
    /// <summary>舌战玩法触发</summary>
    public static class DebateTrigger
    {
        private static bool s_installed = false;

        /// <summary>安装触发点（由 DebateIntegration.Install 调用一次）</summary>
        public static void Install()
        {
            if (s_installed) return;
            s_installed = true;

            // **确定性**地进入舌战，不存在"交涉失败之后再按概率赌一次"的路径。
            //
            // 现在这条路由 `DiplomacyActionBase.Perform → TryHandOverToDebate`
            // → `ForceDiplomacyDebate` 承担（`LastResult == Debate` 才会触发）。
            // 若这里继续订阅 `OnDiplomacyFailed`，同一类交涉会多出一个概率入口 ——
            // 那正是与"只有 Debate 三态才进舌战"冲突的地方。
            //
            // 方法 `OnDiplomacyFailed` 保留：将来若要恢复"失败后舌战"的可选项，
            // 重新订阅一行即可，不必重写判定逻辑。
        }

        /// <summary>
        /// 招募(登用)失败后的入口 —— 由 Person.JobRecruitPerson 的失败分支调用。
        /// </summary>
        /// <param name="recruiter">招募者（执行登用的武将）</param>
        /// <param name="target">被招募者（目标人才）</param>
        /// <param name="targetCity">登用成功后目标加入的城市（即 JobRecruitPerson 的 targetCity）</param>
        /// <returns>
        /// 舌战是否接管了这次登用。
        /// true 时调用方（JobRecruitPerson）应当**立刻返回**：这次的功绩 / 经验 / 技术点与"行动结束"
        /// 都交给舌战处理（结算在 Debate.ParamSetWinner，行动结束由 DebateConsequence 在舌战结束时补上），
        /// 原流程不该再往下走；false（概率没中 / 身份不符 / 已在舌战中）则照旧走原失败流程。
        /// </returns>
        public static bool OnRecruitFailed(Person recruiter, Person target, City targetCity)
        {
            // 按需求：登用失败触发舌战只对"在野武将 / 没有势力的俘虏"生效
            if (!CanRecruitFailTriggerDebate(target))
                return false;

            return TryTrigger(recruiter, target, DebateRules.GetRecruitFailChance(),
                DebateChallengeFlow.Source.RecruitFail, "登用失败",
                () => DebateConsequence.RegisterRecruit(recruiter, target, targetCity));
        }

        /// <summary>
        /// 登用失败时该目标是否允许进入舌战。
        ///
        /// 按需求只有两类：**在野武将**（未出仕、无势力）、**没有势力的俘虏**。
        /// 其余（敌方 / 他势力在职武将、有势力的俘虏）不触发 —— 它们本来就"登不动"，
        /// 靠舌战翻盘会绕过势力归属规则。
        /// </summary>
        public static bool CanRecruitFailTriggerDebate(Person target)
        {
            if (target == null) return false;
            if (target.IsDead) return false;

            // 在野（未出仕）
            if (target.IsWild) return true;

            // 没有势力的俘虏（例如所属势力已灭亡，只剩下俘虏身份）
            if (target.IsPrisoner && target.BelongForce == null) return true;

            return false;
        }

        /// <summary>外交交涉失败（订阅 DiplomacyActionBase.OnDiplomacyFailed）</summary>
        private static void OnDiplomacyFailed(DiplomacyActionBase action, int penalty)
        {
            if (action == null) return;

            // 按需求排除：宣战与送礼不触发舌战（送礼失败本来也不发这个事件，这里一并挡掉）
            if (!IsDiplomacyTypeAllowed(action.ActionType))
                return;

            Person diplomat = action.Diplomat;             // 使者
            Person rival = GetDebateOpponent(action);      // 对方代表（通常就是军师）
            TryTrigger(diplomat, rival, DebateRules.GetDiplomacyFailChance(),
                DebateChallengeFlow.Source.DiplomacyFail, "外交失败",
                () => DebateConsequence.RegisterDiplomacy(diplomat, rival, action, penalty));
        }

        /// <summary>
        /// **强制**进入外交舌战，不掷概率。
        ///
        /// try_reinforce` 返回三态，其中 `Debate` 表示"这次交涉被拖进舌战"，
        /// 是**确定性**的一步，不是"失败之后再赌一次"。
        /// 旧实现把所有 `Debate` 都折算成 50% 成功率，等于丢掉了舌战这条支线。
        ///
        /// 调用方（各 Action 的 `Perform`）在 `LastResult == Debate` 时调用本方法；
        /// 返回 true 表示舌战已接管，调用方**必须直接 return**，不要落地失败结算 ——
        /// 舌战结束后由 <see cref="DebateConsequence"/> 把发起行为改判为成功或保持失败。
        /// </summary>
        /// <param name="action">外交行为</param>
        /// <returns>舌战是否接管</returns>
        public static bool ForceDiplomacyDebate(DiplomacyActionBase action)
        {
            if (action == null) return false;
            if (!IsDiplomacyTypeAllowed(action.ActionType)) return false;

            Person diplomat = action.Diplomat;
            Person rival = GetDebateOpponent(action);
            if (diplomat == null || rival == null) return false;
            if (DebateManager.Instance != null && DebateManager.Instance.IsDebating) return false;
            if (DebateChallengeFlow.IsPending) return false;

            // An already adjudicated proposal may also arrive via Action.Perform
            // (outside the ordinary accept / decline window). Give the local ruler
            // MSG 5359 here, without turning a player's explicit refusal into a debate.
            if (action.LastResult == DiplomacyRules.Result.Debate &&
                (IsPlayerControl(diplomat) || IsPlayerControl(action.Receiver.mGovernor)) &&
                !ScenarioTestMode.ShouldAutoConfirmDialog)
                return Sango.Render.DiplomacyEvent.QueueDebate(action);

            // 先登记改判，再开舌战：开局被否决（Request 返回 false）时撤掉登记。
            // penalty 传 **-1** 作为哨兵：表示"这次外交的失败结算还没落地"，
            // 舌战打输时 DebateConsequence 需要补一次 PerformWithoutCheck(false)。
            // 旧的"失败后按概率进舌战"路径传的是真实惩罚值（>=0），那边不能重复结算。
            DebateConsequence.RegisterDiplomacy(diplomat, rival, action, -1);

            bool started = DebateChallengeFlow.Request(
                diplomat, rival, DebateChallengeFlow.Source.DiplomacyFail, false);

            if (!started)
                DebateConsequence.ClearPending();

            return started;
        }

        /// <summary>
        /// 该外交类型是否允许触发舌战。
        /// 按需求排除：宣战（本就要打，不必辩）与送礼（不算交涉）不触发。
        /// </summary>
        public static bool IsDiplomacyTypeAllowed(DiplomacyActionType type)
        {
            return type is DiplomacyActionType.Alliance or DiplomacyActionType.Truce
                or DiplomacyActionType.Exchange or DiplomacyActionType.Annex or DiplomacyActionType.Reinforce;
        }

        /// <summary>
        /// 选外交舌战的对方代表
        ///
        ///   · 候选身份：君主 / 都督 / 太守 / 一般（<c>Mibun_Kunshu..Mibun_Ippan</c>）；
        ///   · 候选地点：与目标君主同处一地，或虽在别处任职、但任职据点的 area_city 与君主所在地相同
        ///     （本项目以"所属都市"近似 area_city —— 港关与其归属都市视为同一个圈）；
        /// · 君主一定在候选内
        ///   · 排序：智力降序 → 魅力降序 → 君主优先 → Id 升序，取第一个。
        ///
        /// 【为什么不再固定取君主】旧实现直接写 <c>Receiver.mGovernor</c>，
        /// 等于"派谁去、对方都只有君主应战"，智力最高的军师永远不出场，
        ///
        /// （取消则回落到君主）。本方法的调用点位于 <c>Perform</c> 的同步结算链路里，
        /// 中途弹框会打断外交结算与演出，因此两侧统一按 AI 分支的排序结果自动取人。
        /// </summary>
        /// <param name="action">外交行为</param>
        /// <returns>应战代表；无接收方势力时返回 null</returns>
        static Person GetDebateOpponent(DiplomacyActionBase action)
        {
            var candidates = GetDebateCandidates(action?.Receiver);
            return candidates.Count == 0 ? null : candidates[0];
        }

        internal static List<Person> GetDebateCandidates(Force receiver)
        {
            var candidates = new List<Person>();
            Person kunshu = receiver?.mGovernor;
            if (kunshu == null) return candidates;
            City kunshuCity = kunshu.CurrentCity ?? kunshu.BelongCity;
            // 5BDD34 / 5BDDB4..5BDDF8. Ports and gates resolve to their city.
            static City Area(City where) => where?.BelongCity ?? where;
            City kunshuArea = Area(kunshu.BelongCity);
            receiver.ForEachPerson(person =>
            {
                if (person == null || person.IsDead)
                    return;
                if (person.BelongForce != receiver)
                    return;
                // 出征中的武将不在城内，不能替君主接战
                if (person.mBelongTroop != null)
                    return;
                if (person.IsPrisoner)
                    return;
                // 身份：君主 / 都督 / 太守 / 一般
                if (person.state != (int)PersonStateType.Governor
                    && person.state != (int)PersonStateType.Commander
                    && person.state != (int)PersonStateType.Leader
                    && person.state != (int)PersonStateType.Normal)
                    return;

                City where = person.CurrentCity ?? person.BelongCity;
                bool sameCity = where != null && where == kunshuCity;
                bool sameArea = !sameCity && kunshuArea != null && where == person.BelongCity &&
                    person.missionType == (int)MissionType.None && Area(where) == kunshuArea;
                if (!sameCity && !sameArea)
                    return;

                candidates.Add(person);
            });

            // 君主一定在候选内
            if (!candidates.Contains(kunshu))
                candidates.Add(kunshu);

            // 智力降序 → 魅力降序 → 君主优先 → Id 升序
            candidates.Sort((a, b) =>
            {
                int c = b.Intelligence.CompareTo(a.Intelligence);
                if (c != 0) return c;
                c = b.Glamour.CompareTo(a.Glamour);
                if (c != 0) return c;
                bool aKunshu = a == kunshu;
                bool bKunshu = b == kunshu;
                if (aKunshu != bKunshu)
                    return aKunshu ? -1 : 1;
                return a.Id.CompareTo(b.Id);
            });

            return candidates;
        }

        /// <summary>
        /// 按概率决定是否进入舌战。
        /// </summary>
        /// <param name="challenger">挑战方（失败方/发起方）</param>
        /// <param name="challenged">应战方</param>
        /// <param name="chancePercent">触发概率（百分比）</param>
        /// <param name="source">发起来源（用于流程与日志）</param>
        /// <param name="reason">原因（仅用于日志）</param>
        /// <param name="onStarted">
        /// 真正开局之前执行的登记回调（登记"待改判的发起行为"）。只有流程确实被接管时才保留；
        /// 开局被否决时本方法会把它撤掉。传 null 表示本次不做改判。
        /// </param>
        /// <returns>是否真的发起了舌战（流程被接管）</returns>
        public static bool TryTrigger(Person challenger, Person challenged, int chancePercent,
            DebateChallengeFlow.Source source, string reason, System.Action onStarted = null)
        {
            if (chancePercent <= 0) return false;
            if (challenger == null || challenged == null || challenger == challenged) return false;
            if (challenger.IsDead || challenged.IsDead) return false;
            // 已经在舌战中就不再叠加；玩家那条线还在等"是否观战"的回答时同样不叠加
            // —— 等待期间 IsDebating 还是 false，只有 IsPending 能挡住，否则会把已登记的改判顶掉。
            if (DebateManager.Instance.IsDebating) return false;
            if (DebateChallengeFlow.IsPending) return false;

            bool playerInvolved = IsPlayerControl(challenger) || IsPlayerControl(challenged);
            if (!playerInvolved && !DebateRules.AllowAIVsAI()) return false;

            // 用 DebateRandom 而不是 GameRandom：与舌战内部其它随机保持同一个来源，
            // 未设种子时它同样转发到工程的 GameRandom，行为一致；设了种子则便于复现测试。
            if (!DebateRandom.Chance(chancePercent)) return false;

            Sango.Log.Info($"【舌战】{reason}触发：{challenger.Name} VS {challenged.Name}"
                + (playerInvolved ? "（玩家参与，询问是否观战）" : "（AI 对战，后台结算）"));

            // 先登记改判、再开局；被否决就把登记撤掉。同一时刻只可能有一场舌战，所以只登记一条。
            if (onStarted != null)
                onStarted();

            if (DebateChallengeFlow.Request(challenger, challenged, source))
                return true;

            if (onStarted != null)
                DebateConsequence.ClearPending();
            return false;
        }

        /// <summary>
        /// 该武将是否由玩家**亲自操作**（玩家直属军团）。
        ///
        /// 与单挑保持一致：判断"要不要弹对话 / 要不要让玩家出牌"一律用它，不用势力级的 Person.IsPlayer ——
        /// 玩家势力里交给 AI 托管（非直属军团）的武将触发舌战时，不该弹对话框，也不该停下来等玩家。
        /// </summary>
        public static bool IsPlayerControl(Person person)
        {
            return person != null && person.IsPlayerControl;
        }
    }
}
