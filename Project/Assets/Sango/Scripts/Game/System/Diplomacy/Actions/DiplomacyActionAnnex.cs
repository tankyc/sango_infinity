using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>
    /// 劝降（Annex）
    ///
    /// 【流程】
    ///      目标城数 / 相邻 / 君主厌恶 / 宁死不降名单）；任一不满足直接不可点，**不消耗资源**；
    ///   2. <see cref="CalculateSuccessRate"/> 跑评分段（`n` vs `性格*7 - like/4 + 100`）；
    /// 3. 成功：**直接吞并**目标势力（`Force.Ruin`）
    ///   4. 失败：友好度 -30，且目标若是玩家则进入禁谈期（本项目目标不可能是玩家，见 CanPerform）。
    ///
    ///     （见 DiplomacyRules.TryAnnex 注释）。
    /// </summary>
    public class DiplomacyActionAnnex : DiplomacyActionBase
    {
        /// <summary>最近一次不可执行的原因（给 UI 提示用）</summary>
        public string FailReason { get; private set; }

        public DiplomacyActionAnnex(Force sender, Force receiver, Person diplomat = null, int resourceValue = 0)
            : base(DiplomacyActionType.Annex, sender, receiver, diplomat, resourceValue)
        {
            // 劝降也要备一份"礼物"
            if (resourceValue == 0)
                ResourceValue = 1000;
        }

        /// <summary>
        /// 检查是否可以执行劝降。
        /// </summary>
        public override bool CanPerform()
        {
            FailReason = null;

            if (Sender == null || Receiver == null || Sender == Receiver)
                return false;

            if (Receiver.IsPlayer)
            {
                FailReason = "不能劝降玩家势力";
                return false;
            }

            if (Receiver.IsAlliance(Sender))
            {
                FailReason = "对方已与我方同盟，无需劝降";
                return false;
            }

            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return false;

            // 场上存活势力数
            int aliveForceCount = 0;
            if (scenario.forceSet != null)
            {
                for (int i = 0; i < scenario.forceSet.Count; i++)
                {
                    Force f = scenario.forceSet[i];
                    if (f != null && f.IsAlive)
                        aliveForceCount++;
                }
            }

            // 已进行的年数
            int elapsedYears = 0;
            if (scenario.Info != null)
            {
                int startYear = scenario.Info.startYear > 0 ? scenario.Info.startYear : scenario.Info.year;
                elapsedYears = scenario.Info.year - startYear;
            }

            bool neighbored = Sender.NeighborForceList != null && Sender.NeighborForceList.Contains(Receiver);
            bool hates = Receiver.mGovernor != null && Sender.mGovernor != null
                         && Receiver.mGovernor.IsHate(Sender.mGovernor);

            string reason;
            bool ok = DiplomacyRules.CanAnnex(
                aliveForceCount,
                elapsedYears,
                Sender.CityCount,
                Receiver.CityCount,
                Sender.FightPower,
                Receiver.FightPower,
                neighbored,
                hates,
                Receiver.mGovernor != null ? Receiver.mGovernor.Name : null,
                out reason);

            if (!ok)
            {
                FailReason = reason;
                return false;
            }

            return true;
        }

        /// <summary>
        /// 劝降判定。
        ///
        /// 旧实现传的是 <c>Sender.mGovernor</c>，等于"派谁去结果都一样"，
        /// 玩家自然觉得"随便派个人成功率也很高"。
        /// </summary>
        public override int CalculateSuccessRate()
        {
            ScenarioVariables variables = Scenario.Cur.Variables;

            // 本项目读性格上的 annexResistance 配置值（胆小 0 / 冷静 1 / 刚胆 2 / 莽撞 3），
            // 不能传 PersonalityId（那是 1 起的表主键，会把 g 整体抬高 7）。
            int personality = Receiver != null && Receiver.mGovernor != null
                            && Receiver.mGovernor.mPersonality != null
                ? Receiver.mGovernor.mPersonality.annexResistance
                : 0;

            // 没有使者就没有"人"可派：势力层面可谈（CanPerform）不代表能出发。
            Person actor = Diplomat;
            if (actor == null)
            {
                LastResult = DiplomacyRules.Result.Failure;
                SuccessRate = 0;
                return 0;
            }

            DiplomacyRules.Result result = DiplomacyRules.TryAnnex(
                actor,
                Receiver != null ? Receiver.mGovernor : null,
                Sender,
                Receiver,
                Sender != null ? Sender.CityCount : 0,
                Receiver != null ? Receiver.CityCount : 0,
                personality,
                variables.difficulty,
                IsProtectingEmperor(Sender));

            LastResult = result;

            // 【显示口径必须等于落地口径】Perform 不再二次掷骰，所以：
            //   Success / SuccessNarrow → 必成（100）
            //   Debate                  → 进舌战（50，胜负另算）
            //   Failure                 → 必败（0）
            // 旧实现走 ToSuccessRate（10 / 50 / 75 / 100），而 Perform 又按这个百分比掷一次骰，
            // 结果是"判失败也有 10% 直接吞并、判舌战有 50% 直接吞并"，成功率被系统性地抬高。
            SuccessRate = (result == DiplomacyRules.Result.Success
                        || result == DiplomacyRules.Result.SuccessNarrow) ? 100
                        : result == DiplomacyRules.Result.Debate ? 50 : 0;
            return SuccessRate;
        }

        /// <summary>
        /// 执行劝降（判定只做一次，结果直接落地）。
        /// </summary>
        public override bool Perform()
        {
            if (!CanPerform())
            {
                GameEvent.OnDiplomacyAnnex?.Invoke(Sender, Receiver, false);
                return false;
            }

            // 没有使者就不出发：CanPerform 只校验"势力层面能否谈"，不代表有人可派。
            // 若继续往下走，CalculateSuccessRate 会判 Failure 并走失败结算（友好度 -30），
            // 等于玩家什么都没做却被扣关系。
            if (Diplomat == null)
            {
                FailReason = "没有可派遣的使者";
                GameEvent.OnDiplomacyAnnex?.Invoke(Sender, Receiver, false);
                return false;
            }

            // 【只判定一次】TryAnnex 内部已含随机段（rand 0~n-1），把三态映射成百分比
            // 再掷一次骰属于双重随机：Failure 会白拿 10% 成功率，Debate 会白拿 50%。
            CalculateSuccessRate();
            DiplomacyRules.Result result = LastResult;

            if (result == DiplomacyRules.Result.Debate && TryHandOverToDebate())
                return false;

            bool success = result == DiplomacyRules.Result.Success
                        || result == DiplomacyRules.Result.SuccessNarrow;

            PerformWithoutCheck(success);
            return success;
        }

        /// <summary>
        /// 势力是否保护皇帝
        /// 皇帝武将所在城的归属势力（本项目沿用 <see cref="Scenario.emperorPersonId"/>，
        /// ≤ 0 表示皇帝已退位/不存在）。对应 `try_annex` 的 `n += 10`。
        /// </summary>
        static bool IsProtectingEmperor(Force force)
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || force == null || scenario.emperorPersonId <= 0 || scenario.personSet == null)
                return false;

            Person emperor = scenario.personSet.Get(scenario.emperorPersonId);
            if (emperor == null || !emperor.IsAlive || emperor.IsDead)
                return false;

            return emperor.BelongCity != null && emperor.BelongCity.BelongForce == force;
        }

        /// <summary>
        /// 不检查条件直接结算（使者抵达后由 DiplomacyManager 回调）。
        /// </summary>
        /// <param name="success">判定结果</param>
        public override void PerformWithoutCheck(bool success)
        {
            if (!success)
            {
                Sender.AddLike(Receiver, DiplomacyRules.AnnexFailLikePenalty);
                Sango.Log.Info($"@外交@{Sender.Name} 劝降 {Receiver.Name} 失败，友好度 " +
                               $"{DiplomacyRules.AnnexFailLikePenalty}（当前 {Sender.GetLike(Receiver)}）");

                // 广播失败事件：DebateTrigger 订阅它，按概率把这次失败转成舌战
                RaiseFailedEvent(-DiplomacyRules.AnnexFailLikePenalty);
                GameEvent.OnDiplomacyAnnex?.Invoke(Sender, Receiver, false);
                return;
            }

            // 成功 = `force_ruin(target, true, actor)`
            // 第二个参数 `true` 是**投降分支**：城池与武将整体并入胜方，
            // 而不是"彻底灭亡"（那个分支会把人全部下野、城池留在原地变成孤儿城）。
            // 本项目对应三步：SurrenderAllBuildings → PersonStateSystem.Recruit → Ruin 收尾。
            //
            // 功绩暂不结算：本项目的功绩入口与使者绑定的口径待 P3 统一后再补。
            //
            //   入口减半 ⇒ 实际 +100。
            //（AI 势力互相吞并，受益方是吞并方 AI，与使者无关），不是本命令的第二段奖励。
            // 两条路径不能叠加到同一次劝降里，否则玩家一次劝降会拿到 +300。
            Sender.GainTechniquePoint(DiplomacyRules.AnnexTechGain);

            // 出使武将本人功绩：
            // 给的是**使者**，不是全势力；数值走 GainPlace.AnnexSuccessMerit（剧本设置可调）。
            if (Diplomat != null)
            {
                int merit = GainValueConfig.Merit(GainPlace.AnnexSuccessMerit);
                Diplomat.GainMerit(merit);
                Sango.Log.Info($"@外交@劝降成功，使者 {Diplomat.Name} 功绩 +{merit}");
            }

            City fallCity = Receiver.CapitalCity;

            // ① 先解救 Receiver 城池及部队中关押的我方（Sender）俘虏，避免并城后出现"自家城里关着自家武将"
            List<Person> senderCaptivesInReceiver = DiplomacyActionExchange.CollectCaptivesHeldBy(Sender, Receiver);
            for (int i = 0; i < senderCaptivesInReceiver.Count; i++)
            {
                Person cap = senderCaptivesInReceiver[i];
                City holdCity = cap.mBelongTroop?.CurrentCity ?? cap.CurrentCity ?? fallCity ?? Sender.CapitalCity;
                PersonStateSystem.Release(cap, holdCity, PersonChangeReason.Released);
            }

            // ② 城池整体并入我方第一军团
            int movedCities = Receiver.SurrenderAllBuildings(Sender);

            // ③ 武将转籍。必须先快照：Recruit 会改 Receiver 的名册，边遍历边改会漏人。
            //    注意排除正被第三方势力关押的在狱俘虏（他们不得因原主公投降而脱离第三方监牢）。
            List<Person> members = new List<Person>();
            Receiver.ForEachPerson(p =>
            {
                if (p != null && p.IsAlive && !p.IsPrisoner)
                    members.Add(p);
            });

            int movedPersons = 0;
            for (int i = 0; i < members.Count; i++)
            {
                Person p = members[i];

                // 落点：优先他原本的所属城（已随城池移交），否则退到对方旧都，再退到我方首都
                City dest = p.BelongCity != null && p.BelongCity.BelongForce == Sender
                    ? p.BelongCity
                    : fallCity;

                if (dest == null || dest.BelongForce != Sender)
                    dest = Sender.CapitalCity;

                if (dest == null || dest.BelongForce != Sender)
                    continue;

                //     if (person->is_kunshu()) person->set_mibun(Mibun_Totoku);
                //     person_change_force(person, by, new_kunshu, PersonForceChangeReason_Surrendered);
                // Recruit 内部有"在职君主不可被收编"的护栏（防止君主被登庸流程误收编），
                // 所以这里必须先显式降级；reason 用 ForceChanged 表示这是合法的君主身份变更
                // （与继任 Force.Succeed 同一口径），SetState 的君主保护会放行。
                if (p.IsGovernor)
                    PersonStateSystem.SetState(p, PersonStateType.Normal, PersonChangeReason.ForceChanged);

                PersonStateSystem.Recruit(p, dest, PersonChangeReason.Employed);
                movedPersons++;
            }

            Sango.Log.Info($"@外交@{Sender.Name} 劝降 {Receiver.Name} 成功：" +
                           $"接收 {movedCities} 座据点、{movedPersons} 名武将");

            // `person_lose_special_items(kunshu, dest_kunshu)`
            // 投降分支 dest_kunshu = 受降方君主，所以是"移交"而不是"销毁"）。
            // 必须在 Ruin 之前做：Ruin 里同一句调用传的是空接收者 = 销毁。
            ItemGrantRules.TransferSpecialItems(Receiver.mGovernor, Sender.mGovernor);

            // ④ 收尾：此时城池与武将都已转走，剩下的只是"标记灭亡 + 广播事件"
            Receiver.Ruin(Sender, fallCity, Sender.mGovernor);

            GameEvent.OnDiplomacyAnnex?.Invoke(Sender, Receiver, true);
        }
    }
}
