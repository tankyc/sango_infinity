using Sango.Core;
using Sango.Core.San11;
using Sango.Core.Debate;
using Sango.Core.Player;
using TalkLine = Sango.Core.GameDialog.TalkData;
using System.Collections.Generic;

namespace Sango.Render
{
    public class DiplomacyEvent : RenderEventBase
    {
        public Person person;
        public DiplomacyActionType actionType;
        public Force receiverForce;
        public City targetCity;
        public int resourceValue;
        /// <summary>任务参数 missionParams4，按类型保存俘虏 Id、停战回合数、援军目标城市 Id 或原盟约 Id。</summary>
        public int captiveId;
        /// <summary>任务参数 missionParams5，换俘时保存交还的俘虏 Id（0 为无筹码），弃盟时保存原盟约标记。</summary>
        public int offerCaptiveId;
        UGUIWindow.OpenSession? decision;
        bool guestVisit;
        UGUIWindow.OpenSession? scene;
        UGUIWindow stage;
        AudienceCues cues;
        Person ruler;
        DiplomacyActionBase pendingProposal;
        System.Action<bool> returnToHall;
        bool? verdict;
        bool suspended;
        System.Action afterSelection;

        /// <summary>
        /// AI 答复在判定后结算，玩家答复在选择时结算。读完、跳过和中断台词都不重复结算。
        /// </summary>
        private bool settled;

        public void Init(Person person, DiplomacyActionType actionType, Force receiverForce, City targetCity, int resourceValue, int captiveId, int offerCaptiveId = 0)
        {
            this.person = person;
            this.actionType = actionType;
            this.receiverForce = receiverForce;
            this.targetCity = targetCity;
            this.resourceValue = resourceValue;
            this.captiveId = captiveId;
            this.offerCaptiveId = offerCaptiveId;
            IsDone = false;
            decision = null;
            guestVisit = false;
            scene = null;
            stage = null;
            pendingProposal = null;
            returnToHall = null;
            verdict = null;
            suspended = false;
            afterSelection = null;
            cues = null;
            ruler = null;
            settled = false;
        }

        // An action sent straight through Perform already has an outcome of
        // Debate. Preserve its exact parties and terms, including both captives.
        internal static bool QueueDebate(DiplomacyActionBase action)
        {
            if (action?.Diplomat == null || action.Receiver?.mGovernor == null ||
                action.LastResult != DiplomacyRules.Result.Debate || !DebateTrigger.IsDiplomacyTypeAllowed(action.ActionType))
                return false;
            var visit = RenderEvent.Instance.Create<DiplomacyEvent>();
            visit.Init(action.Diplomat, action.ActionType, action.Receiver, action.Receiver.CapitalCity, action.ResourceValue, 0);
            visit.pendingProposal = action;
            RenderEvent.Instance.Add(visit);
            return true;
        }

        /// <summary>
        /// 按任务参数还原本次外交行为（含交换/赎回涉及的俘虏）。
        /// 保证演出里展示的武将名字、成功率判定与最终释放的俘虏是同一组人。
        /// </summary>
        /// <returns>外交行为实例</returns>
        internal DiplomacyActionBase CreateMissionAction()
        {
            if (pendingProposal != null) return pendingProposal;
            DiplomacyManager diplomacyManager = GameSystem.GetSystem<DiplomacyManager>();
            return diplomacyManager.CreateDiplomacyAction(actionType, person.BelongForce, receiverForce, person,
                resourceValue, captiveId, offerCaptiveId);
        }

        public override bool Update(Scenario scenario, float deltaTime)
        {
            // 客席不打开外交场景，不能把缺少场景窗口当作关闭或放弃。
            if (guestVisit) return IsDone && !Sango.Core.Debate.DebateManager.Instance.IsDebating;
            if (returnToHall != null)
            {
                if (DebateManager.Instance.IsDebating || DebateChallengeFlow.IsPending) return false;
                var reply = returnToHall;
                returnToHall = null;
                if (!verdict.HasValue || scene?.IsOpen != true || IsDone)
                {
                    IsDone = true;
                    return true;
                }
                if (suspended) San11Audience.Resume(stage);
                suspended = false;
                reply(verdict.Value);
            }
            if (afterSelection != null && scene?.IsOpen == true && !IsDone)
            {
                if (decision?.IsOpen == true) return false;
                decision = null;
                var resume = afterSelection;
                afterSelection = null;
                resume();
            }
            if (scene?.IsOpen == false || (decision?.IsOpen == false && !settled))
            {
                // 窗口被强制关闭，不能替玩家作决定或永远等待。
                IsDone = true;
                return true;
            }
            return base.Update(scenario, deltaTime);
        }

        /// <summary>
        /// 幂等结算。使者返程由 Person.UpdateMission 在入队后安排。无论从哪条路径（玩家选择 / 自动判定）调用，只生效一次。
        /// </summary>
        void Settle(bool result)
        {
            if (settled) return;
            settled = true;
            decision = null;
            // A pre-adjudicated exchange owns its explicit captives. Never
            // substitute a freshly selected pair if one escaped in the meantime.
            if (pendingProposal != null)
            {
                pendingProposal.PerformWithoutCheck(result);
                return;
            }

            // 带上任务参数里的俘虏 Id，结算时释放出发时约定的武将
            GameSystem.GetSystem<DiplomacyManager>().ExecuteDiplomacyMission(result, person, actionType, receiverForce, resourceValue, captiveId, offerCaptiveId);
        }

        /// <summary>
        /// 返回 null 表示舌战已接管结算，演出层不再结算第二次。
        /// </summary>
        bool? ResolveGuestResult(DiplomacyActionBase action)
        {
            if (action == null || !action.CanPerform()) return false;
            action.CalculateSuccessRate();
            if (action.TryHandOverToDebate())
            {
                settled = true;
                IsDone = true;
                return null;
            }
            return action.LastResult == DiplomacyRules.Result.Success
                || action.LastResult == DiplomacyRules.Result.SuccessNarrow;
        }

        void OpenDecision(string name, System.Action accept, System.Action decline, DiplomacyActionExchange exchange = null)
        {
            try
            {
                var window = Window.Instance.Open(name, actionType, person, receiverForce,
                    resourceValue, accept, decline, exchange);
                if (!settled) decision = new UGUIWindow.OpenSession(window?.ugui_instance);
            }
            catch (System.Exception e)
            {
                IsDone = true;
                Sango.Log.Error($"打开外交决定窗口失败：{e}");
            }
        }

        void Talk(List<TalkLine> lines, System.Action completed)
        {
            GameDialog.Instance.OpenAudienceTalk(lines, completed, onAbandoned: () => IsDone = true);
        }

        public override void Exit(Scenario scenario)
        {
            afterSelection = null;
            returnToHall = null;
            if (scene?.IsOpen == true) Window.Instance.Close("window_city_diplomacy_scene");
            scene = null;
            stage = null;
        }

        public override void Enter(Scenario scenario)
        {
            if (person.IsPlayer || receiverForce.IsPlayer)
            {
                // 5B2E2A: a player ruler cannot be annexed by an envoy.
                if (actionType == DiplomacyActionType.Annex && receiverForce.IsPlayer)
                {
                    IsDone = true;
                    return;
                }
                stage = Window.Instance.Open("window_city_diplomacy_scene")?.ugui_instance;
                scene = new UGUIWindow.OpenSession(stage);
                cues = new AudienceCues();
                ruler = receiverForce.mGovernor;
                San11Audience.Open(stage, receiverForce, person, cues);
                switch (actionType)
                {
                    case DiplomacyActionType.Alliance:
                        PlayNegotiation(
                            $"{person.BelongForce.ColorName}军的{person.ColorName}远道而来辛苦了。\n立刻让我听听你的来意吧！",
                            $"此次前来不为其他。\n是想请问可否与我方{person.BelongForce.ColorName}军\n缔结同盟呢？",
                            "什么，同盟……？\n嗯嗯……",
                            $"那么就和{person.BelongForce.ColorName}军缔结同盟吧。",
                            $"与{person.BelongForce.ColorName}军缔结同盟，\n毕竟是不可能的事。\n就当做没有过这回事好了。");
                        break;
                    case DiplomacyActionType.Truce:
                        PlayNegotiation(
                            $"{person.BelongForce.ColorName}军的{person.ColorName}，此来何意？",
                            "连年征战，两败俱伤。\n我家主公愿与贵军休兵停战，不知意下如何？",
                            "休兵停战……容我想想。",
                            "也罢，就暂且休兵吧。",
                            "停战？恕难从命。");
                        break;
                    case DiplomacyActionType.DeclareWar:
                        // 宣战恒成功（Action 的成功率固定 100），这里仍然走同一条演出/结算链
                        PlayNegotiation(
                            $"{person.BelongForce.ColorName}军的{person.ColorName}，有何贵干？",
                            "我代表我家主公前来通告：\n自今日起，我方与贵军断绝往来！",
                            null,
                            "既然如此，战场上见吧。",
                            "哦？那便拭目以待。");
                        break;
                    case DiplomacyActionType.Annex:
                        PlayNegotiation(
                            $"{person.BelongForce.ColorName}军的{person.ColorName}，忽然造访所为何事？",
                            "贵军已无回天之力。\n若肯归顺我方，可保全军上下性命无虞。",
                            "你是来劝降的？",
                            "……罢了，我等愿降。",
                            "宁死不降！请回吧。");
                        break;
                    case DiplomacyActionType.Exchange:
                        {
                            // 台词必须点出具体武将名，并按“交换 / 赎回 / 归还”使用不同措辞
                            DiplomacyActionExchange exchange = CreateMissionAction() as DiplomacyActionExchange;
                            if (exchange == null || !exchange.CanPerform())
                            {
                                Settle(false);
                                Talk(new List<TalkLine>
                                {
                                    new TalkLine { person = person, onShown = cues.Farewell, text = "俘虏或赎金的情况已有变化，此次交涉只得作罢。" }
                                }, () => { IsDone = true; });
                                break;
                            }
                            Person offer = exchange.OfferCaptive;
                            Person request = exchange.RequestCaptive;
                            string openText = $"{person.BelongForce.ColorName}军的{person.ColorName}，来谈什么？";
                            string proposeText;
                            string acceptText;
                            string refuseText;

                            if (offer != null && request != null)
                            {
                                // 双向交换：交还对方被俘武将，换回己方被俘武将
                                string payment = resourceValue > 0 ? $"另付{resourceValue}金，" : "";
                                proposeText = $"我军愿交还贵军的{offer.Name}，{payment}\n换回我方被俘的{request.Name}。";
                                acceptText = $"用{request.Name}换回{offer.Name}么……\n此言有理，就此交换吧。";
                                refuseText = $"{offer.Name}与{request.Name}之事，不必再提。";
                            }
                            else if (request != null)
                            {
                                // 纯赎回：没有交还筹码，只能用金帛赎回己方被俘武将
                                proposeText = $"我军愿以{resourceValue}金赎回贵军关押的{request.Name}，\n还望贵军念在两国之谊成全。";
                                acceptText = $"既然贵军诚意赎回{request.Name}，\n那便依此办吧。";
                                refuseText = $"{request.Name}乃我军重要战俘，岂能轻易赎回。";
                            }
                            else
                            {
                                // 单向归还：只交还对方被俘武将，不索要回报
                                string payment = resourceValue > 0 ? $"并奉上{resourceValue}金，" : "";
                                proposeText = $"我军愿归还贵军的{offer.Name}，\n{payment}以修两家之好。";
                                acceptText = $"贵军肯放还{offer.Name}，\n我军自当铭记此情。";
                                refuseText = $"归还{offer.Name}？此事容后再议。";
                            }
                            PlayNegotiation(openText, proposeText, "嗯……你提出的条件，我已明白了。", acceptText, refuseText, exchange);
                        }
                        break;
                    case DiplomacyActionType.Reinforce:
                        var assistance = CreateMissionAction() as DiplomacyActionReinforce;
                        string target = assistance?.ReinforceCity?.Name;
                        PlayNegotiation(
                            $"{person.BelongForce.ColorName}军的{person.ColorName}，可是有求于我？",
                            string.IsNullOrEmpty(target) ? "我军正与强敌苦战，\n恳请贵军念在同盟之谊，发兵相助！" :
                                $"我军正与强敌苦战，\n恳请贵军出兵攻打{target}，以解燃眉之急！",
                            "援军……眼下还能调动多少兵马呢？",
                            "既是同盟，自当相助。",
                            "我军自顾不暇，恕难从命。");
                        break;
                    case DiplomacyActionType.SendGift:
                        PlayNegotiation(
                            $"{person.ColorName}，别来无恙！",
                            $"我代表我家主公{person.BelongForce.mGovernor.ColorName}向您呈上最真挚的情谊。\n此次携带{resourceValue}金，还请{ruler.ColorName}笑纳！",
                            "哦……",
                            $"既然{person.BelongForce.mGovernor.ColorName}这么有心意，那我就收下了！",
                            null);
                        break;
                    default:
                        IsDone = true;
                        break;
                }
            }
            else
            {
                GameSystem.GetSystem<DiplomacyManager>().ExecuteDiplomacyMission(person, actionType, receiverForce, resourceValue, captiveId, offerCaptiveId);
                IsDone = true;
            }
        }

        // 68A1B0 / 68A780. Keep line boundaries explicit, including the second
        // dialogue opened after a player decision. Never infer a cue from text.
        void PlayNegotiation(string greeting, string proposal, string consideration, string yes, string no,
            DiplomacyActionExchange exchange = null)
        {
            var lines = new List<TalkLine>
            {
                new TalkLine { person = ruler, text = greeting, onShown = cues.Welcome },
                new TalkLine { person = person, text = proposal, onShown = cues.Propose }
            };
            if (consideration != null)
                lines.Add(new TalkLine { person = ruler, text = consideration, onShown = cues.Consider });

            var action = exchange ?? CreateMissionAction();
            // 68A98C / 68C3FE. A captive on either side or an unavailable
            // reinforcement source bypasses the decision and the debate.
            bool blocked = false, hatesSender = false;
            if (actionType == DiplomacyActionType.Alliance)
            {
                var captive = AllianceCaptive(receiverForce, person.BelongForce);
                blocked = captive != null || AllianceCaptive(person.BelongForce, receiverForce) != null;
                var sender = person.BelongForce.mGovernor;
                hatesSender = sender != null && ruler.IsHate(sender);
                if (captive != null)
                    no = $"我军的{captive.Name}还关在贵军手里。\n连人都不肯放，还谈什么同盟！";
                else if (hatesSender)
                    no = $"要我与{sender.Name}结盟？\n此事休要再提！";
            }
            if (action is DiplomacyActionReinforce reinforce)
            {
                var reason = ReinforcementRefusal(reinforce);
                blocked = reason != null;
                no = reason ?? no;
            }

            void Reply(bool accepted)
            {
                // A surrender may change the receiving force before these lines are displayed.
                lines.Add(new TalkLine
                {
                    person = ruler, text = accepted ? yes : no,
                    onShown = head =>
                    {
                        // SE 12 / 13 belong to final answers only. A provisional
                        // refusal before rebuttal also plays motion 130, silently.
                        bool afterMotion = !accepted && actionType == DiplomacyActionType.Alliance;
                        if (!afterMotion && actionType != DiplomacyActionType.DeclareWar)
                            San11Sound.Play(accepted ? 12 : 13);
                        if (accepted) cues.Accept(head);
                        else cues.Refuse(head);
                        if (afterMotion) San11Sound.Play(13); // 68AA53 -> 68AA6A
                    }
                });
                if (actionType != DiplomacyActionType.SendGift)
                    lines.Add(new TalkLine { person = person, text = Farewell(accepted), onShown = cues.Farewell });
                Talk(lines, () => FinishAudience(accepted, exchange));
            }

            // A supplied proposal has already rolled Debate. The normal
            // receiving ruler's dialog only returns yes or no (68A9F8).
            if (pendingProposal != null)
            {
                Challenge(action, lines, Reply);
                return;
            }
            if (!blocked && receiverForce.IsPlayer && actionType != DiplomacyActionType.SendGift)
            {
                Talk(lines, () =>
                {
                    if (scene?.IsOpen != true || IsDone) { IsDone = true; return; }
                    cues.Listen();
                    lines.Clear();
                    void Answer(bool accepted)
                    {
                        if (settled || IsDone || scene?.IsOpen != true) return;
                        Settle(accepted);
                        Reply(accepted);
                    }
                    var name = exchange == null ? "window_city_diplomacy_player_check_dialog" : "window_city_diplomacy_exchange_check";
                    OpenDecision(name, () => Answer(true), () => Answer(false), exchange);
                });
                return;
            }

            bool result = actionType == DiplomacyActionType.SendGift;
            // 5B1FC2: a skilled envoy can still reason with a hostile ruler.
            if (hatesSender && !blocked)
            {
                var rules = Scenario.Cur?.Variables;
                blocked = rules?.diplomacyDebateFeatureIds == null || (rules.diplomacyDebateBusinessMask & 1) == 0 ||
                    !System.Array.Exists(rules.diplomacyDebateFeatureIds, id => id > 0 && person.HasFeature(id));
            }
            if (!result && !blocked && action?.CanPerform() == true)
            {
                action.CalculateSuccessRate();
                if (action.LastResult == DiplomacyRules.Result.Debate && DebateTrigger.IsDiplomacyTypeAllowed(actionType))
                {
                    Challenge(action, lines, Reply);
                    return;
                }
                result = action.LastResult is DiplomacyRules.Result.Success or DiplomacyRules.Result.SuccessNarrow;
            }
            Settle(result);

            var delay = RenderEvent.Instance.Create<DelayEvent>();
            delay.Init(1, () =>
            {
                if (scene?.IsOpen == true && !IsDone) Reply(result);
                else IsDone = true;
            });
            AddChild(delay);
        }

        string Farewell(bool accepted) => (actionType, accepted) switch
        {
            (DiplomacyActionType.Alliance, true) => "两家自此并肩而战。\n在下回去复命，告辞了！",
            (DiplomacyActionType.Truce, true) => "多谢，我这就回去传令退兵。告辞了！",
            (DiplomacyActionType.Exchange, true) => "多谢成全。\n在下这就回去复命，告辞了！",
            (DiplomacyActionType.Annex, true) => "从今往后，同心共济。\n在下先行告辞！",
            (DiplomacyActionType.Reinforce, true) => "有贵军相助，前线有望了。告辞！",
            (DiplomacyActionType.Reinforce, false) => "那我只好如实回禀了。告辞。",
            _ => "既如此，在下告辞。"
        };

        // 5BD190 -> 5BD090, highest merit prisoner held by the sender.
        // BeCaptiveList belongs to the captive's original force.
        internal static Person AllianceCaptive(Force owner, Force holder)
        {
            Person best = null;
            if (owner?.BeCaptiveList == null || holder == null) return null;
            foreach (var captive in owner.BeCaptiveList)
                if (captive?.BelongForce == owner && DiplomacyActionExchange.GetHolder(captive) == holder &&
                    (best == null || captive.merit > best.merit))
                    best = captive;
            return best;
        }

        // 5CD5B0 -> 5CD760. Infinity records the attack target, not a fixed
        // source. Consider every adjacent city rather than blaming the capital
        // when another city has enough supplies.
        internal static int SupplyShortage(City source, bool controlled)
        {
            if (source?.freePersons == null || source.freePersons.Count == 0) return 1;
            if (source.troops < (controlled ? 5000 : 10000)) return 2;
            if (source.food < (controlled ? 1 : 10000)) return 3;
            if (controlled) return 0;
            for (int kind = (int)ItemStoreKindType.Sword; kind <= (int)ItemStoreKindType.Horse; kind++)
                if (source.itemStore?.GetNumber(kind) >= 5000) return 0;
            return 4;
        }

        internal static string ReinforcementRefusal(DiplomacyActionReinforce proposal)
        {
            var ally = proposal.Receiver;
            var target = proposal.ReinforceCity;
            if (ally == null) return null;
            int reason = -1;
            void Check(City source)
            {
                if (source == null || reason == 0 || source.BelongForce != ally ||
                    (target != null && !source.IsNeighborKyoten(target))) return;
                int problem = SupplyShortage(source, source.IsPlayer);
                // Later checks imply that more of the dispatch criteria passed.
                if (problem == 0 || problem > reason) reason = problem;
            }
            if (target != null) ally.ForEachCity(Check);
            else Check(ally.CapitalCity);
            var enemy = target?.BelongForce;
            if (enemy == ally || enemy == proposal.Sender) enemy = null;
            return reason switch
            {
                1 => "眼下没有能领兵出征的武将，\n只好请贵军另想办法了。",
                2 => "城中兵力不足，实在抽不出援军。",
                3 => "军中缺粮，将士们如何远行？\n恕我不能出兵。",
                4 => "兵器甲胄尚未备齐，\n此时派兵无异于让将士送命。",
                _ when enemy != null && ally.IsAlliance(enemy) => $"我军与{enemy.Name}军有盟约在先，不能背盟出兵。",
                _ when enemy != null && ally.IsTruce(enemy) => $"我军与{enemy.Name}军尚在停战期内，不能出兵。",
                _ => null
            };
        }

        void Challenge(DiplomacyActionBase action, List<TalkLine> lines, System.Action<bool> reply)
        {
            var candidates = DebateTrigger.GetDebateCandidates(action.Receiver);
            bool choose = action.Receiver.IsPlayer && DebateTrigger.IsPlayerControl(ruler);
            bool interactive = choose || DebateTrigger.IsPlayerControl(person);
            if (candidates.Count == 0 || DebateManager.Instance.IsDebating || DebateChallengeFlow.IsPending)
            {
                Decline();
                return;
            }

            void Decline()
            {
                if (settled || IsDone) return;
                Settle(false);
                if (scene?.IsOpen == true) reply(false);
                else IsDone = true;
            }

            void Begin(Person rival, bool watch)
            {
                if (settled || IsDone) return;
                if (interactive && scene?.IsOpen != true) { IsDone = true; return; }
                var manager = DebateManager.Instance;
                if (manager.IsDebating || !manager.CanStartDebate(person, rival))
                {
                    Decline();
                    return;
                }
                if (watch) San11Audience.Suspend(stage);
                DebateConsequence.RegisterAudience(action, rival, result => verdict = result);
                bool started = false;
                try
                {
                    started = manager.StartDebate(person, rival, watch);
                }
                finally
                {
                    if (!started)
                    {
                        DebateConsequence.ClearPending();
                        if (watch) San11Audience.Resume(stage);
                        Decline();
                    }
                }
                if (!started) return;
                settled = true;
                suspended = watch;
                if (interactive) returnToHall = reply;
                else IsDone = true;
            }

            // Delegated corps keep the original silent, automatic debate.
            if (!interactive)
            {
                lines.Clear();
                Begin(candidates[0], false);
                return;
            }
            void Respond(Person rival)
            {
                if (scene?.IsOpen != true || IsDone) return;
                lines.Clear();
                lines.Add(ResponseLine(rival, choose));
                Talk(lines, () =>
                {
                    if (scene?.IsOpen != true || IsDone) { IsDone = true; return; }
                    lines.Clear();
                    cues.Listen();
                    DebateChallengeFlow.AskWatch(person, rival, watch => Begin(rival, watch), () => IsDone = true);
                });
            }
            AddChallengeLines(lines, choose);
            Talk(lines, () =>
            {
                if (scene?.IsOpen != true || IsDone) { IsDone = true; return; }
                if (!choose) { Respond(candidates[0]); return; }
                cues.Listen();
                SelectRespondent(candidates, Respond);
            });
        }

        // 5BDE65..5BDF5F, MSG 5359. A cancelled selection defaults to the
        // ruler. Defer the next line until the selector has actually closed.
        void SelectRespondent(List<Person> candidates, System.Action<Person> respond)
        {
            var selector = GameSystem.GetSystem<PersonSelectSystem>();
            if (selector == null || ScenarioTestMode.ShouldAutoConfirmDialog)
            {
                respond(ruler);
                return;
            }
            Person selected = ruler;
            selector.Start(candidates, new List<Person>(), 1, picked =>
            {
                if (picked?.Count == 1 && candidates.Contains(picked[0])) selected = picked[0];
            }, new List<ObjectSortTitle> { PersonSortFunction.SortByName,
                PersonSortFunction.SortByIntelligence, PersonSortFunction.SortByGlamour }, "请选择应辩武将", -1);
            decision = new UGUIWindow.OpenSession(Window.Instance.GetWindow("window_object_selector")?.ugui_instance);
            afterSelection = () =>
            {
                if (GameSystemManager.Instance.CurrentCommand == selector) GameSystemManager.Instance.Back(selector);
                respond(selected);
            };
        }

        // Each proposal has its own pre-debate exchange. Only the envoy's
        // rebuttal to a provisional refusal uses command 58.
        internal void AddChallengeLines(List<TalkLine> lines, bool rebuttal)
        {
            if (rebuttal && actionType != DiplomacyActionType.Annex)
            {
                var (decline, challenge) = actionType switch
                {
                    DiplomacyActionType.Alliance => ("这份盟约，我看就算了吧。", "且慢！可否请一位大人，与我辩一辩两军联手的利害？"),
                    DiplomacyActionType.Truce => ("此时休战，于我军有何益处？请回吧。", "还请容在下说完。哪位愿与我论一论战与和？"),
                    DiplomacyActionType.Exchange => ("这等条件，我难以答应。", "还有几分利害，请听我细说之后再作决断！"),
                    _ => ("眼下我军无力增援，请回吧。", "此事也关乎贵军安危。请容在下与诸位一辩！")
                };
                lines.Add(new TalkLine { person = ruler, text = decline, onShown = cues.Refuse });
                lines.Add(new TalkLine { person = person, text = challenge, onShown = cues.Challenge });
                return;
            }
            string invitation = actionType switch
            {
                DiplomacyActionType.Alliance => "结盟一事牵涉甚广，\n且说说两军联手有何好处？",
                DiplomacyActionType.Annex => "事关全军将士的前途，\n我还想听听你的道理。",
                DiplomacyActionType.Truce => "停战于我何益？\n你若能说服我方辩士，我再考虑。",
                DiplomacyActionType.Exchange => "这般交换，恐怕我军吃亏。\n不妨先辩个分明。",
                _ => "出兵相助，代价不小。\n你还有什么理由能说服我？"
            };
            lines.Add(new TalkLine { person = ruler, text = invitation, onShown = cues.Speak });
        }

        TalkLine ResponseLine(Person rival, bool rebuttal)
        {
            if (rebuttal)
                return new TalkLine { person = ruler, onShown = cues.Listen,
                    text = rival == ruler ? "也罢，就由我亲自与你一辩。" : $"好，{rival.Name}，你来与使者辩上一辩！" };
            return new TalkLine { person = rival, onShown = cues.Listen, text = actionType switch
            {
                DiplomacyActionType.Alliance => "两家若结盟，当如何互助？愿闻高见。",
                DiplomacyActionType.Annex => "你要我军归降，先过我这一关！",
                DiplomacyActionType.Truce => "既要罢兵，便由我来领教阁下的高论。",
                DiplomacyActionType.Exchange => "既是换人，双方总得各有所得。请讲吧。",
                _ => "援军能否出动，且听你如何说服我。"
            } };
        }

        void FinishAudience(bool accepted, DiplomacyActionExchange exchange)
        {
            if (IsDone) return;
            if (!accepted || (exchange == null && actionType != DiplomacyActionType.Annex))
            {
                IsDone = true;
                return;
            }
            if (scene?.IsOpen == true) Window.Instance.Close("window_city_diplomacy_scene");
            scene = null;
            if (actionType == DiplomacyActionType.Annex)
            {
                if (!receiverForce.IsAlive) AddChild(new ForceFallCompleteEvent { force = receiverForce });
                IsDone = true;
                return;
            }
            // 5CC826..5CC878, MSG 5474. The release has already assigned a
            // route. Only display it, never move the person a second time.
            var released = exchange.RequestCaptive ?? exchange.OfferCaptive;
            if (released == null || released.IsPrisoner || released.BelongCity == null)
            {
                IsDone = true;
                return;
            }
            int turns = released.DistanceDays(released.CurrentCity);
            string eta = turns < 0 || turns >= CityDistanceTable.Unreachable
                ? "" : $"（预计{System.Math.Max(1, turns) * 10}日后返回）";
            San11Sound.Play(10);
            GameDialog.Instance.OpenWithCleanup(GameDialog.DialogStyle.ClickSay, $"{released.Name}已获释放。{eta}",
                () => IsDone = true, () => IsDone = true, null, () => IsDone = true);
        }
    }
}
