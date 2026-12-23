using Sango.Core.Player;
using Sango.Render;
using Sango.UI;
using System.Collections.Generic;
using System.Text;

namespace Sango.Core
{
    [GameSystem]
    public class PersonRecruit : GameSystem
    {
        public Person target;
        public Person recruitor;
        public City fallCity;
        public Troop atker;
        public int recruitType;
        public int tryLimit;
        public int result = 0;

        /// <summary>
        /// "不限次数"标记：<see cref="tryLimit"/> 取此值时，登用失败后可以无限重试。
        ///
        /// 【原版依据】破城 / 击破部队的俘虏处置是 `player_judgement` 的
        /// `while(true)` 循环（s11_sys_event_capture.cpp:521-558）：
        /// 登用失败只把尝试次数 +1，该俘虏仍留在未决队列里回到对话框，
        /// 玩家想试几次就试几次，直到主动改成收押 / 释放 / 处斩。
        /// 原先统一按固定 3 次处理，与原版不一致。
        /// </summary>
        public const int UnlimitedTry = -1;

        /// <summary>
        /// 批量登庸（一键登庸 / 多选）在"不限次数"下的单次上限。
        ///
        /// 批量流程是"对同一个人连续掷 N 次"，原版没有对应逻辑；
        /// 直接按无限循环会在登用概率为 0（例如被禁止仕官）时死循环，
        /// 因此这里给一个有限上限，仍然远大于原来的固定次数。
        /// </summary>
        const int BatchUnlimitedMaxTry = 10;

        /// <summary>当前是否还能发起登用（不限次数模式恒为 true）</summary>
        public bool CanTryRecruit => tryLimit == UnlimitedTry || tryLimit > 0;

        /// <summary>消耗一次登用机会（不限次数模式不扣）</summary>
        void ConsumeTry()
        {
            if (tryLimit != UnlimitedTry)
                tryLimit--;
        }

        /// <summary>登用机会是否已用完（不限次数模式恒为 false）</summary>
        public bool IsTryExhausted => (tryLimit != UnlimitedTry && tryLimit <= 0) || AlreadyRecurited();
        public System.Action<PersonRecruit> doneAction;
        public List<Person> all_persons;
        List<Person> recruited_list = new List<Person>();

        /// <summary>
        /// 目标是否为"势力尚存的君主"：这类武将不可被登用/收押，只能释放或斩首。
        ///
        /// 势力已灭亡的君主（下野后 state 变成 Unemployed）不在此列 ——
        /// 他只是一介在野武将，可以被收押、可以被招募。
        /// </summary>
        public bool IsTargetGovernor => target != null && target.IsActiveGovernor;

        bool AlreadyRecurited()
        {
            if (all_persons == null) return false;
            if (recruited_list.Count == 0) return false;
            // 注意不能因为"两个列表人数相等"就直接判定已登用：
            // 一批里成功 N 人、失败 N 人时数量相同，但与失败者根本不是同一批对象。
            // 只有 all_persons 里每个人都确实登用过才是 true。
            for (int i = 0; i < all_persons.Count; i++)
            {
                if (!recruited_list.Contains(all_persons[i])) return false;
            }
            return true;
        }

        public void Start(Person recruitor, Person target, int recruitType, int tryLimit, System.Action<PersonRecruit> doneAction)
        {
            recruited_list.Clear();
            all_persons = null;
            result = 0;
            this.tryLimit = tryLimit;
            this.recruitor = recruitor;
            this.fallCity = null;
            this.atker = null;
            this.target = target;
            this.recruitType = recruitType;
            this.doneAction = doneAction;
            Push();
        }

        public void Start(City fallCity, Troop atker, Person target, int recruitType, int tryLimit, System.Action<PersonRecruit> doneAction)
        {
            recruited_list.Clear();
            all_persons = null;
            result = 0;
            this.tryLimit = tryLimit;
            this.recruitor = atker.BelongForce.mGovernor;
            this.fallCity = fallCity;
            this.atker = atker;
            this.target = target;
            this.recruitType = recruitType;
            this.doneAction = doneAction;
            Push();
        }

        public void Start(City fallCity, Troop atker, Person target, List<Person> target_list, int recruitType, int tryLimit, System.Action<PersonRecruit> doneAction)
        {
            recruited_list.Clear();
            result = 0;
            this.tryLimit = tryLimit;
            this.recruitor = atker.BelongForce.mGovernor;
            this.fallCity = fallCity;
            this.atker = atker;
            this.target = target;
            this.recruitType = recruitType;
            this.doneAction = doneAction;
            all_persons = new List<Person>(target_list);
            Push();
        }

        public void Start(Troop atker, Person target, int recruitType, int tryLimit, System.Action<PersonRecruit> doneAction)
        {
            recruited_list.Clear();
            all_persons = null;
            result = 0;
            this.tryLimit = tryLimit;
            this.recruitor = atker.Leader;
            this.fallCity = null;
            this.atker = atker;
            this.target = target;
            this.recruitType = recruitType;
            this.doneAction = doneAction;
            Push();
        }

        public override void OnEnter()
        {
            Window.Instance.Open("window_person_recruit_info");
        }

        public override void OnDestroy()
        {
            Window.Instance.Close("window_person_recruit_info");
        }

        public override void HandleEvent(CommandEventType eventType, Cell cell, UnityEngine.Vector3 clickPosition, bool isOverUI)
        {

        }

        string[] talk = new string[]
        {
            "杀了我吧，我是不会加入你们的！！",
            "休想让我替你卖命！！",
            "宁死不降！！"
        };


        // 招募
        public void RecruitTarget()
        {
            // 规则：君主(主公)不可被登用，只能释放或斩首
            if (IsTargetGovernor)
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay, "此人乃一方之主，岂能屈居人下！只能释放或斩首。", () => { }, target);
                return;
            }

            if (CanTryRecruit)
            {
                if (fallCity != null)
                    result = recruitor.JobRecruitPerson(target, fallCity, recruitType) == true ? 1 : 0;
                else
                    result = recruitor.JobRecruitPerson(target, recruitType) == true ? 1 : 0;
                ConsumeTry();

                if (result == 1)
                {
                    San11.San11Sound.Play(6);
                    // 确定 / 取消两条路径都要收尾，避免窗口被取消关闭时演出停在原地
                    System.Action finish = () =>
                    {
                        Back();
                        doneAction?.Invoke(this);
                    };
                    GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay,
                        $"{target.ColorName}愿为主公献犬马之劳", finish, finish, target);
                    return;
                }

                // 【失败反馈】"发现武将"流程（recruitType 0）在这里只有一次登用机会，
                // 旧实现失败后什么都不弹、紧接着就关窗，玩家看到的就是"点招募没有任何反馈"。
                // 与 RecruitTarget2（登庸武将）保持同一口径：失败弹拒绝台词，再按次数收尾。
                // 若失败已交给舌战接管（DebateChallengeFlow / DebateManager），则不弹拒绝台词，
                // 避免和舌战的对话抢队列。
                bool debateTookOver = Sango.Core.Debate.DebateChallengeFlow.IsPending
                    || Sango.Core.Debate.DebateManager.Instance.IsDebating;
                if (debateTookOver)
                {
                    CloseIfTryExhausted();
                    return;
                }

                San11.San11Sound.Play(7);
                GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay,
                    talk[GameRandom.Range(0, talk.Length)],
                    () => CloseIfTryExhausted(), () => CloseIfTryExhausted(), target);
                return;
            }

            CloseIfTryExhausted();
        }

        /// <summary>登用机会用完且非俘虏处置流程时，关闭窗口并通知调用方</summary>
        void CloseIfTryExhausted()
        {
            if (IsTryExhausted && atker == null && fallCity == null)
            {
                Back();
                doneAction?.Invoke(this);
            }
        }

        public void RecruitTarget2()
        {
            if (all_persons != null)
            {
                List<Person> list = new List<Person>();
                foreach (Person person in all_persons)
                    if (!recruited_list.Contains(person))
                        list.Add(person);
                GameSystem.GetSystem<PersonSelectSystem>().Start(list, new List<Person>(), list.Count, OnPersonRecruit, PersonSortFunction.DefaultSortList, "选择");
                return;
            }

            // 规则：君主(主公)不可被登用，只能释放或斩首
            if (IsTargetGovernor)
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay, "此人乃一方之主，岂能屈居人下！只能释放或斩首。", () => { }, target);
                return;
            }

            if (CanTryRecruit)
            {
                if (fallCity != null)
                    result = recruitor.JobRecruitPerson(target, fallCity, recruitType) == true ? 1 : 0;
                else
                    result = recruitor.JobRecruitPerson(target, recruitType) == true ? 1 : 0;
                if (result == 0)
                {
                    // 登用失败若已经进入舌战（或正在问"是否观战"），就不再弹"宁死不降"的拒绝台词，
                    // 否则这句失败台词会跟舌战的台词/对话框抢队列。
                    bool debateTookOver = Sango.Core.Debate.DebateChallengeFlow.IsPending
                        || Sango.Core.Debate.DebateManager.Instance.IsDebating;
                    if (!debateTookOver)
                    {
                        San11.San11Sound.Play(7);
                        GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay, talk[GameRandom.Range(0, talk.Length)], () =>
                        {
                        }, target);
                    }
                }
                else if (result == 1)
                {
                    San11.San11Sound.Play(6);
                    GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay, $"{target.ColorName}愿为主公献犬马之劳", () =>
                    {
                        Back();
                        doneAction?.Invoke(this);
                    }, target);
                }
                ConsumeTry();
            }
        }


        // 释放
        public void ReleaseTarget()
        {
            if (all_persons != null)
            {
                GameSystem.GetSystem<PersonSelectSystem>().Start(all_persons, new List<Person>(), all_persons.Count, OnPersonRelease, PersonSortFunction.DefaultSortList, "选择");
                return;
            }

            result = 2;
            Force releaseForce = atker?.BelongForce ?? fallCity?.BelongForce;
            // 【户口治理】释放按身份分流：
            //   · 俘虏 → Release（解除俘虏：原势力存活则回家，否则落野）；
            //   · 在野 / 未发现 → 本就没有户口，无需处理；
            //   · 在籍 → ReturnHome（回所属城待命）。
            // 原实现直接 SetMission(PersonReturn, BelongCity)，俘虏的 BelongCity 为空时
            // 会挂出一个无目的地的返程任务，是"放了人却回不来"的根源。
            if (target.IsPrisoner)
                PersonStateSystem.Release(target, target.CurrentCity);
            else if (target.IsValid && !target.IsWild && !target.Invisible)
                PersonStateSystem.ReturnHome(target);
            GameEvent.OnPersonRelease?.Invoke(target, releaseForce);
            Back();
            doneAction?.Invoke(this);
        }

        // 斩首
        public void KillTarget()
        {
            if (all_persons != null)
            {
                GameSystem.GetSystem<PersonSelectSystem>().Start(all_persons, new List<Person>(), all_persons.Count, OnPersonKill, PersonSortFunction.DefaultSortList, "选择");
                return;
            }

            result = 3;
            Force executeForce = atker?.BelongForce ?? fallCity?.BelongForce;
            // 处决：死因显式传 Execute，死亡播报交给紧随其后的 OnPersonExecute，
            // 避免同一次斩首在消息栏出现"XX病逝了"+"我方斩杀了XX"两条。
            target.Dead(PersonDeathCause.Execute);
            GameEvent.OnPersonExecute?.Invoke(target, executeForce);
            Back();
            doneAction?.Invoke(this);
        }

        // 收押
        public void DetainTarget()
        {
            if (all_persons != null)
            {
                List<Person> detainCandidates = all_persons.FindAll(p => p != null && !p.IsActiveGovernor);
                if (detainCandidates.Count == 0)
                {
                    GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay, "此人乃一方之主，只能释放或斩首。", () => { }, target);
                    return;
                }
                GameSystem.GetSystem<PersonSelectSystem>().Start(detainCandidates, new List<Person>(), detainCandidates.Count, OnPersonDetain, PersonSortFunction.DefaultSortList, "选择");
                return;
            }

            // 规则：君主(主公)不可收押，只能释放或斩首
            if (IsTargetGovernor)
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay, "此人乃一方之主，只能释放或斩首。", () => { }, target);
                return;
            }

            result = 3;
            if (fallCity != null)
                fallCity.AddCaptive(target);
            else if (atker != null)
                atker.AddCaptive(target);
            Back();
            doneAction?.Invoke(this);
        }

        public void Cancel()
        {
            if (all_persons != null)
            {
                for (int i = 0; i < all_persons.Count; i++)
                {
                    Person person = all_persons[i];
                    if (person == null)
                        continue;
                    if (person.IsPrisoner)
                        PersonStateSystem.Release(person, person.CurrentCity ?? fallCity ?? atker?.CurrentCity, PersonChangeReason.Released);
                    else
                        PersonStateSystem.ReturnHome(person);
                    GameEvent.OnPersonRelease?.Invoke(person, recruitor != null ? recruitor.BelongForce : null);
                }
                all_persons.Clear();
            }
            result = -1;
            Back();
            doneAction?.Invoke(this);
        }


        void OnPersonRecruit(List<Person> persons)
        {
            if (persons == null || persons.Count == 0)
                return;

            // 【登用失败也要有反馈】批量登用里，旧实现对每人连续掷 N 次后
            // 失败就什么都不提示，玩家点完"登用"只会看到窗口关掉/重新打开，
            // 不知道是成功、失败还是没执行。这里统计失败者，整批都没成功时统一播报。
            List<Person> failed = null;
            int successCount = 0;

            for (int i = 0; i < persons.Count; i++)
            {
                Person person = persons[i];
                // 不限次数模式在批量流程里必须有上限：这里是"对同一人连续掷 N 次"，
                // 原版没有批量对应逻辑，按无限循环会在概率 0（被禁止仕官等）时死循环。
                int maxTry = tryLimit == UnlimitedTry ? BatchUnlimitedMaxTry : tryLimit;
                bool recruited = false;
                for (int j = 0; j < maxTry; j++)
                {
                    if (fallCity != null)
                        result = recruitor.JobRecruitPerson(person, fallCity, recruitType) == true ? 1 : 0;
                    else
                        result = recruitor.JobRecruitPerson(person, recruitType) == true ? 1 : 0;

                    if (result == 1)
                    {
                        San11.San11Sound.Play(6);
                        recruited = true;
                        successCount++;
                        // 只有真正登用成功才记入"已登用"集合：
                        // 失败者必须仍能被再次选择、再次登用（不限次数语义）。
                        recruited_list.Add(person);
                        GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay, $"{person.ColorName}愿为主公献犬马之劳", () =>
                        {

                        }, person);
                        all_persons.Remove(person);
                        break;
                    }
                }

                if (!recruited)
                {
                    if (failed == null)
                        failed = new List<Person>();
                    failed.Add(person);
                }
            }

            if (all_persons.Count == 0)
            {
                Back();
                doneAction?.Invoke(this);
                return;
            }

            if (successCount == 0 && failed != null && failed.Count > 0)
            {
                San11.San11Sound.Play(7);
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < failed.Count; i++)
                {
                    if (i > 0)
                        sb.Append("、");
                    sb.Append(failed[i].ColorName);
                }
                GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay,
                    $"很遗憾，{sb}拒绝了我方的登用。", () => { }, failed[0]);
            }

            // 还有未处置的人：刷新到第一个剩余俘虏，让玩家继续登用 / 收押 / 释放 / 斩首
            target = all_persons[0];
            RefreshUI();
        }


        void OnPersonRelease(List<Person> persons)
        {
            if (persons == null || persons.Count == 0)
                return;

            for (int i = 0; i < persons.Count; i++)
            {
                Person person = persons[i];
                Force releaseForce = atker?.BelongForce ?? fallCity?.BelongForce;
                // 与 ReleaseTarget 同一口径：俘虏走 Release，在籍走 ReturnHome，在野/未发现无户口无需处理
                if (person.IsPrisoner)
                    PersonStateSystem.Release(person, person.CurrentCity);
                else if (person.IsValid && !person.IsWild && !person.Invisible)
                    PersonStateSystem.ReturnHome(person);
                GameEvent.OnPersonRelease?.Invoke(person, releaseForce);
                all_persons.Remove((Person)person);
            }

            if (all_persons.Count == 0)
            {
                Back();
                doneAction?.Invoke(this);
            }
            else
            {
                target = all_persons[0];
                RefreshUI();
            }
        }

        void OnPersonKill(List<Person> persons)
        {
            if (persons == null || persons.Count == 0)
                return;

            for (int i = 0; i < persons.Count; i++)
            {
                Person person = persons[i];
                Force executeForce = atker?.BelongForce ?? fallCity?.BelongForce;
                // 批量斩首：同 KillTarget，死因 Execute 由 OnPersonExecute 负责播报
                person.Dead(PersonDeathCause.Execute);
                GameEvent.OnPersonExecute?.Invoke(person, executeForce);
                all_persons.Remove((Person)person);
            }

            if (all_persons.Count == 0)
            {
                Back();
                doneAction?.Invoke(this);
            }
            else
            {
                target = all_persons[0];
                RefreshUI();
            }
        }

        void OnPersonDetain(List<Person> persons)
        {
            if (persons == null || persons.Count == 0)
                return;

            for (int i = 0; i < persons.Count; i++)
            {
                Person person = persons[i];
                if (person == null || person.IsActiveGovernor)
                    continue;
                if (fallCity != null)
                    fallCity.AddCaptive(person);
                else if (atker != null)
                    atker.AddCaptive(person);
                all_persons.Remove((Person)person);
            }

            if (all_persons.Count == 0)
            {
                Back();
                doneAction?.Invoke(this);
            }
            else
            {
                target = all_persons[0];
                RefreshUI();
            }
        }

        void RefreshUI()
        {
            Window.Instance.Close("window_person_recruit_info");
            Window.Instance.Open("window_person_recruit_info");
        }
    }
}
