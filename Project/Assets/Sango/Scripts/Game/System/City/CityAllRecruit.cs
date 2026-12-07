using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Sango.Core.Player
{
    /// <summary>
    /// 一键登庸：批量调用原有登庸逻辑。
    /// 核心不变：成功率（RecruitPersonProbability）、军师推荐算法、行动力消耗、
    /// 登庸结果处理（JobRecruitPerson）全部沿用原逻辑，
    /// 只把“单目标单选执行武将”合并为“多目标 + 自动逐一推荐执行武将”。
    ///
    /// 关键约定：
    ///  · target[i] 与 personList[i] 索引一一对应（一个目标对应一个执行武将）；
    ///  · 执行武将不可重复，后续目标推荐时排除已占用的执行武将；
    ///  · 无执行武将的目标保留在列表里（personList[i] == null），不静默删除；
    ///  · 执行前统一校验行动力，避免执行到一半行动力不足；
    ///  · 执行阶段只按既定对应关系循环调用 JobRecruitPerson，不再重新推荐。
    /// </summary>
    [GameSystem]
    public class CityAllRecruit : CityBaseSystem
    {
        public string customTargetTitleName;
        public List<ObjectSortTitle> customTargetTitleList;

        /// <summary>候选目标武将（全地图在野武将 + 本城在野/俘虏；敌方在职武将不再纳入）</summary>
        public List<Person> targetList = new List<Person>();

        /// <summary>玩家选中的目标武将（索引与 personList 一一对应）</summary>
        public List<Person> target = new List<Person>();

        /// <summary>与 target 索引一一对应的执行武将；null 表示该目标没有可用执行武将</summary>
        public new List<Person> personList = new List<Person>();

        /// <summary>与 target 索引一一对应的登庸概率（军师推荐公式结果；无执行武将时为 0）</summary>
        public List<int> recruitProbabilities = new List<int>();

        /// <summary>已被前面目标占用的执行武将（推荐时排除）</summary>
        readonly List<Person> usedActionPersons = new List<Person>();

        /// <summary>是否存在无执行武将的目标</summary>
        public bool hasUnavailable;

        /// <summary>
        /// 供选择目标武将的列表界面（UIObjectSelector）查询“目标是否已被我方派出登庸”的静态委托。
        /// 仅本系统从 OnEnter 到 OnDestroy 期间注册，避免影响配属等其他选择场景。
        /// </summary>
        public static System.Func<Person, bool> IsTargetDispatchedQuery;

        public CityAllRecruit()
        {
            customTargetTitleName = "登庸";
            customTitleName = "一键登庸";
            customMenuName = "人事/一键登庸";
            customMenuOrder = 2500;
            windowName = "window_city_allrecruit";
        }

        protected override bool MenuCanShow()
        {
            return TargetCity.IsCityBase();
        }

        public override bool IsValid
        {
            get
            {
                // 走本城口径：人才府会让登用 AP 减半，门禁必须与结算(City.JobRecruitPerson)一致，
                // 否则会出现"行动力 10 时按钮亮着、显示要 20"的错位
                return TargetCity.freePersons.Count > 0 &&
                    TargetCity.BelongCorps.ActionPoint >= TargetCity.GetJobCostAP(CityJobType.RecruitPerson);
            }
        }

        /// <summary>单次登庸行动力消耗（走本城口径：人才府减半，与结算一致）</summary>
        public int GetJobAP()
        {
            return TargetCity.GetJobCostAP(CityJobType.RecruitPerson);
        }

        public override void OnEnter()
        {
            personList.Clear();
            target.Clear();
            usedActionPersons.Clear();
            recruitProbabilities.Clear();
            hasUnavailable = false;

            customTargetTitleList = new List<ObjectSortTitle>()
            {
                PersonSortFunction.SortByName,
                // 名字后紧跟一列：本势力是否已派出武将前去登庸该目标（○ / ✕）
                PersonSortFunction.GetSortByRecruitDispatched(TargetCity.BelongForce),
                PersonSortFunction.SortByBelongForce,
                PersonSortFunction.SortByState,
                PersonSortFunction.SortByLoyalty,
                PersonSortFunction.GetSortByDistanceDay(TargetCity),
                PersonSortFunction.SortByBelongCity,
                PersonSortFunction.SortByCurrentCity,
                PersonSortFunction.SortByCommand,
                PersonSortFunction.SortByStrength,
                PersonSortFunction.SortByIntelligence,
                PersonSortFunction.SortByPolitics,
                PersonSortFunction.SortByGlamour,
            };

            targetList.Clear();

            // 【按人去重】候选来自 wildPersons + 本城 captiveList 两份名册，二者历史上可能重叠
            // （同一人因迁城 / 下野 / 读档重登记同时挂在两处或两座城），
            // 会让登庸目标列表里同一个人出现两行。名册写入侧已在 City.AddWildPerson 收口，
            // 这里按 Person 再去一次，保证界面一行一个目标。
            HashSet<Person> seen = new HashSet<Person>();

            // 【性能】原为 citySet + 各城三个名册的嵌套 ForEach(lambda)，
            // 每座城每次候选刷新都分配 1 个闭包 + 1 个委托，这里全部改为按下标遍历。
            City[] allCityArray = Scenario.Cur.citySet.objects;
            for (int ci = 1; ci < allCityArray.Length; ci++)
            {
                City x = allCityArray[ci];
                if (x == null)
                    continue;
                if (!x.IsSameForce(TargetCity))
                {
                    // 【只收在野】一键登庸不再把全地图在职敌将纳入候选：
                    // 敌方在职武将只能回到普通单体登庸（有军师门槛与距离限制），
                    // 避免一次点击就对全地图敌将批量挖角。本分支只保留敌方城中的在野武将。
                    for (int yi = 0; yi < x.wildPersons.Count; yi++)
                    {
                        Person y = x.wildPersons[yi];
                        if (y == null)
                            continue;
                        // 【君主不可登用】与原版 get_employable_person_list 一致
                        // （s11_sys_person_order_personnel.cpp:904-954：Mibun_Kunshu 不在候选身份内）。
                        // 势力灭亡后君主会下野（state → Unemployed），届时才重新进入候选。
                        if (y.state == (int)PersonStateType.Governor)
                            continue;
                        if (y.IsBannedFrom(TargetCity.BelongForce) || y.IsSpecialPerson)
                            continue;
                        if (seen.Add(y))
                            targetList.Add(y);
                    }
                }
                else
                {
                    for (int yi = 0; yi < x.wildPersons.Count; yi++)
                    {
                        Person y = x.wildPersons[yi];
                        if (y == null)
                            continue;
                        // 【君主不可登用】同上
                        if (y.state == (int)PersonStateType.Governor)
                            continue;
                        if (y.IsBannedFrom(TargetCity.BelongForce) || y.IsSpecialPerson)
                            continue;
                        if (seen.Add(y))
                            targetList.Add(y);
                    }
                    for (int yi = 0; yi < x.captiveList.Count; yi++)
                    {
                        Person y = x.captiveList[yi];
                        // 【君主不可登用】旧实现只在 allPersons 分支排除了君主，俘虏名单漏了，
                        // 导致成为俘虏的君主（state 仍可能是 Governor）出现在一键登庸列表里。
                        if (y == null || y.state == (int)PersonStateType.Governor)
                            continue;
                        if (!y.IsSpecialPerson && seen.Add(y))
                            targetList.Add(y);
                    }
                }
            }
            targetList.Sort((a, b) =>
            {
                if (a.state == b.state)
                {
                    if (a.loyalty == b.loyalty)
                    {
                        return a.DistanceDays(TargetCity).CompareTo(b.DistanceDays(TargetCity));
                    }
                    else
                    {
                        return a.loyalty.CompareTo(b.loyalty);
                    }
                }
                else
                {
                    return -a.state.CompareTo(b.state);
                }
            });

            Window.Instance.Open(windowName);

            // 注册“是否已派出登庸”查询委托，供选择目标武将的列表界面显示圈圈标记
            IsTargetDispatchedQuery = p => IsTargetDispatched(p);
        }

        public override void OnDestroy()
        {
            IsTargetDispatchedQuery = null;
            // 销毁时清空选择残留：任何方式退出（返回/执行/切换系统）后再次进入都是一张白纸
            ClearSelection();
            Window.Instance.Close(windowName);
        }

        /// <summary>
        /// 被选择武将窗口弹回（Back）时，确保一键登庸窗口重新可见。
        /// 框架 GameSystem.OnBack 默认为空，原登庸窗口靠“从未被关闭”自然露出；
        /// 此处显式兜底，避免选择窗口关闭后本窗口仍处于隐藏状态。
        /// </summary>
        public override void OnBack(ICommandEvent whoGone)
        {
            base.OnBack(whoGone);
            Window.WindowInterface win = Window.Instance.GetWindow(windowName);
            if (win != null && !win.IsVisible())
                win.Open();
        }

        /// <summary>
        /// 清空当前选择（退出界面 / 挂起恢复时调用，避免上次的 target 残留导致重复登庸）。
        /// </summary>
        public void ClearSelection()
        {
            target.Clear();
            personList.Clear();
            usedActionPersons.Clear();
            recruitProbabilities.Clear();
            hasUnavailable = false;
        }

        /// <summary>
        /// 目标选择发生变化后，重新建立“目标 → 执行武将”对应关系。
        /// 每个目标单独按原军师推荐公式 RecruitPersonProbability 选最优执行武将；
        /// 已分配的执行武将不再参与后续目标推荐（执行武将不可重复）；
        /// 没有可用执行武将的目标保留在列表中（personList[i] == null）。
        /// </summary>
        public void SetTargets(List<Person> targets)
        {
            target.Clear();
            if (targets != null)
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    Person p = targets[i];
                    if (p != null && !target.Contains(p))
                        target.Add(p);
                }
            }

            personList.Clear();
            usedActionPersons.Clear();
            recruitProbabilities.Clear();
            hasUnavailable = false;

            // 不可执行的目标（无执行武将 / 推荐概率低于原版军师阈值 30）直接过滤掉，
            // 只保留能真正登庸的：列表所见即所得，不显示"无可用执行武将"占位行。
            for (int i = 0; i < target.Count; i++)
            {
                int prob;
                Person action = RecommendActionPerson(target[i], out prob);
                if (action == null)
                {
                    target.RemoveAt(i);
                    i--;
                    continue;
                }
                personList.Add(action);
                recruitProbabilities.Add(prob);
                usedActionPersons.Add(action);
            }
        }

        /// <summary>
        /// 军师推荐：遍历 TargetCity.freePersons，排除已占用的执行武将，
        /// 按 RecruitPersonProbability 选择概率最高且 &gt; 0 者（与原版“无合适人选”口径一致：
        /// 概率为 0 表示登庸必定失败，不作为推荐人选）；一个都没有则返回 null。
        /// </summary>
        Person RecommendActionPerson(Person dest)
        {
            int probability;
            return RecommendActionPerson(dest, out probability);
        }

        /// <summary>
        /// 军师推荐（带概率输出）：同上，额外返回最优执行武将的登庸概率，
        /// 供“打开自动推荐”按概率从高到低排序。
        /// </summary>
        Person RecommendActionPerson(Person dest, out int probability)
        {
            probability = 0;
            Person best = null;
            int bestProbability = 0;

            // 【一键登庸刻意不套军师承诺门槛】用固定阈值 30，与军师智力无关。
            //
            // 原因：本方法的返回值同时决定"哪些目标会被保留"——
            // SetTargets 对拿不到执行武将的目标直接 RemoveAt 删掉。
            // 若按军师智力（最高可到 100）过滤，玩家手动勾选的目标会被大批删除，
            // 智力 100 的军师会让整张列表直接清空。一键登庸是批量便利功能，
            // 不该被军师的保守程度绑架。
            // 军师进言只作用于【单体登用】（CityRecruit.SetTarget）——那里玩家看到的是
            // "军师敢不敢打包票"，且随时可以在选择器里自己挑人，不会卡死。
            int threshold = ForceAI.DefaultCounsellorConfidenceThreshold;

            for (int i = 0; i < TargetCity.freePersons.Count; i++)
            {
                Person candidate = TargetCity.freePersons[i];
                if (usedActionPersons.Contains(candidate))
                    continue;
                // 已派出登庸任务的执行武将（在途）不参与推荐：第二回合打开自动排除，
                // 避免同一个武将反复被派去登庸
                if (candidate.missionType == (int)MissionType.PersonRecruitPerson)
                    continue;

                int prob = GameFormula.Instance.RecruitPersonProbability(candidate, dest, Person.ResolveRecruitType(dest));
                if (prob >= threshold && prob > bestProbability)
                {
                    bestProbability = prob;
                    best = candidate;
                }
            }
            probability = bestProbability;
            return best;
        }

        /// <summary>
        /// 打开界面时自动推荐（不再要求玩家先点“选择目标武将”）：
        /// 遍历全部候选目标，排除已派去登庸的目标，按军师推荐公式为每个目标
        /// 分配一个不重复的执行武将（概率 ≥ 固定阈值 30 才算有推荐，不受军师智力影响），
        /// 按登庸概率从高到低排序，最多取到行动力上限（行动力/单次消耗 与
        /// 可用执行武将数 的较小值）。
        /// 没有任何可推荐目标时 target 保持为空，UI 显示“暂无推荐登庸武将”。
        /// </summary>
        public void AutoRecommend()
        {
            target.Clear();
            personList.Clear();
            usedActionPersons.Clear();
            recruitProbabilities.Clear();
            hasUnavailable = false;

            int maxByAP = TargetCity.BelongCorps.ActionPoint / GetJobAP();
            int limit = Mathf.Min(TargetCity.freePersons.Count, maxByAP);
            if (limit <= 0)
                return;

            List<Person> recTargets = new List<Person>();
            List<Person> recActions = new List<Person>();
            List<int> recProbs = new List<int>();

            for (int i = 0; i < targetList.Count && recTargets.Count < limit; i++)
            {
                Person dest = targetList[i];
                if (dest == null || IsTargetDispatched(dest))
                    continue;
                int prob;
                Person action = RecommendActionPerson(dest, out prob);
                if (action == null)
                    continue; // 无可用执行武将（概率为 0）→ 不推荐
                usedActionPersons.Add(action); // 立即占用，后续目标推荐时排除
                recTargets.Add(dest);
                recActions.Add(action);
                recProbs.Add(prob);
            }

            // 按概率从高到低稳定排序（概率相同保持 targetList 原始顺序）
            for (int i = 1; i < recProbs.Count; i++)
            {
                Person t = recTargets[i];
                Person a = recActions[i];
                int p = recProbs[i];
                int j = i - 1;
                while (j >= 0 && recProbs[j] < p)
                {
                    recTargets[j + 1] = recTargets[j];
                    recActions[j + 1] = recActions[j];
                    recProbs[j + 1] = recProbs[j];
                    j--;
                }
                recTargets[j + 1] = t;
                recActions[j + 1] = a;
                recProbs[j + 1] = p;
            }

            int count = Mathf.Min(limit, recTargets.Count);
            for (int i = 0; i < count; i++)
            {
                target.Add(recTargets[i]);
                personList.Add(recActions[i]);
                recruitProbabilities.Add(recProbs[i]);
                usedActionPersons.Add(recActions[i]);
            }
        }

        /// <summary>总行动力消耗 = 单次登庸消耗 × 有执行武将的目标数</summary>
        public int GetTotalAP()
        {
            int count = 0;
            for (int i = 0; i < personList.Count; i++)
            {
                if (personList[i] != null)
                    count++;
            }
            return count * GetJobAP();
        }

        /// <summary>
        /// 一键登庸按钮是否可点击：
        /// 已选择目标 && 每个目标都有执行武将 && 行动力足够。
        /// </summary>
        public bool CanExecute()
        {
            if (target.Count <= 0 || hasUnavailable)
                return false;
            return TargetCity.BelongCorps.ActionPoint >= GetTotalAP();
        }

        /// <summary>
        /// 本军团中正在外执行登庸任务的武将（异城登庸派发后 missionType = PersonRecruitPerson，
        /// 执行武将离开本城去目标武将所在城登庸）。这些武将已不在 freePersons 里，
        /// 系统推荐不会重复选他们；UI 显示出来，让玩家知道“谁已经派出去了”，
        /// 避免误以为执行武将不足或重复操作。
        /// </summary>
        public List<Person> GetDispatchedRecruitingPersons()
        {
            List<Person> result = new List<Person>();
            if (TargetCity == null || TargetCity.BelongForce == null)
                return result;
            // 直接读势力级任务队列（O(在任务人数)），不再遍历全势力名册
            List<Person> missionPersons = TargetCity.BelongForce.MissionPersons;
            for (int i = 0; i < missionPersons.Count; i++)
            {
                Person p = missionPersons[i];
                if (p != null && p.IsAlive
                    && p.missionType == (int)MissionType.PersonRecruitPerson)
                    result.Add(p);
            }
            return result;
        }

        /// <summary>
        /// 目标武将是否已经被我方派出登庸（已有执行武将的登庸任务指向该武将）。
        /// 在途的执行武将会去登庸该目标，玩家再选它会造成重复派发/行动力浪费。
        /// </summary>
        public bool IsTargetDispatched(Person dest)
        {
            if (dest == null || TargetCity == null || TargetCity.BelongForce == null)
                return false;
            // 势力级任务队列：O(在任务人数)，不是 O(城×人)
            return TargetCity.BelongForce.IsRecruitingTarget(dest);
        }

        /// <summary>
        /// 真正执行：按既定 target[i] ↔ personList[i] 对应关系，
        /// 依次调用原有 TargetCity.JobRecruitPerson(personList[i], target[i])，
        /// 不重新推荐、不改变原有登庸规则。
        /// 执行前统一校验行动力，任何目标行动力不足都不开始执行。
        /// </summary>
        public override void DoJob()
        {
            if (target.Count <= 0)
            {
                Done();
                return;
            }

            // ① 统一行动力检查（不执行任何登庸，避免半执行状态）
            int totalAP = GetTotalAP();
            if (TargetCity.BelongCorps.ActionPoint < totalAP)
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay,
                    $"行动力不足，需要 {totalAP} 点行动力，当前只有 {TargetCity.BelongCorps.ActionPoint} 点。",
                    () => { }, TargetCity.BelongForce.mCounsellor);
                return;
            }

            // ② 存在无执行武将的目标 → 不执行
            if (hasUnavailable)
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay,
                    "有目标武将没有可用执行武将，无法一键登庸。",
                    () => { }, TargetCity.BelongForce.mCounsellor);
                return;
            }

            // ③ 先关闭一键登庸窗口（界面立即消失；只 Close 窗口、不 Done 系统——
            //    Done() 会把 currentSystem 整个收尾，系统结束后再执行 JobRecruitPerson
            //    登庸不生效、后续提示也不弹——正是"没效果、消息框消失"的根因）。
            Window.Instance.Close(windowName);

            // ④ 按既定对应关系依次执行原有登庸逻辑（系统仍存活，与原有 DoJob 一致：
            //    先执行登庸，成功后再 Done 收尾）
            //    用 out dispatched 区分"真的派出 / 当场结算"与"被前置校验拦下"：
            //    旧实现只看返回值，会把"禁仕官 / 君主 / 目标无城 / 不在空闲名册"这类
            //    什么都没做的失败也当成"已派发任务"，玩家既看不到结果也看不到原因。
            List<Person> dispatched = null;   // 异城出使（任务已派发）
            List<Person> settled = null;      // 同城就地结算（结果由 CityRecruitPersonEvent 播报）
            List<Person> skipped = null;      // 前置校验未通过，什么都没做
            for (int i = 0; i < target.Count && i < personList.Count; i++)
            {
                Person action = personList[i];
                Person dest = target[i];
                if (action == null)
                    continue;

                bool immediate = TargetCity.JobRecruitPerson(action, dest, out bool didDispatch);
                if (!didDispatch)
                {
                    if (skipped == null)
                        skipped = new List<Person>();
                    skipped.Add(dest);
                }
                else if (immediate)
                {
                    if (settled == null)
                        settled = new List<Person>();
                    settled.Add(dest);
                }
                else
                {
                    if (dispatched == null)
                        dispatched = new List<Person>();
                    dispatched.Add(dest);
                }
            }

            // ⑤ 登庸执行完毕后再收尾系统（触发 Done 链：OnDone→OnDestroy→窗口关闭等）
            Done();

            // ⑥ 统一结果反馈：无论成败都给出明确提示，避免"点完决定什么都没发生"。
            //    同城结算的具体成败由 CityRecruitPersonEvent 演出播报，这里只提示已执行。
            ShowExecuteResult(settled, dispatched, skipped);

            // ⑥ 执行完成，清空已选目标/执行武将。
            //    防止窗口未完全关闭时再次打开选择界面出现残留预选，导致目标被重复登庸。
            target.Clear();
            personList.Clear();
            usedActionPersons.Clear();
            hasUnavailable = false;
        }

        /// <summary>
        /// 一键登庸执行后的统一结果提示。
        /// 旧实现只对"返回值 false"的目标弹"任务已派发"，而同城就地结算的目标没有任何提示，
        /// 被前置校验拦下的目标又被误报成"已派发"，玩家看到的就是"没有结果反馈"。
        /// </summary>
        void ShowExecuteResult(List<Person> settled, List<Person> dispatched, List<Person> skipped)
        {
            bool hasSettled = settled != null && settled.Count > 0;
            bool hasDispatched = dispatched != null && dispatched.Count > 0;
            bool hasSkipped = skipped != null && skipped.Count > 0;

            StringBuilder sb = new StringBuilder();
            if (!hasSettled && !hasDispatched && !hasSkipped)
            {
                sb.Append("没有可执行的登庸目标。");
            }
            else
            {
                AppendResultLine(sb, "就地登庸（结果稍后播报）", settled);
                AppendResultLine(sb, "已派出使", dispatched);
                AppendResultLine(sb, "无法执行", skipped);
            }

            GameDialog.Instance.Open(GameDialog.DialogStyle.ClickSay, sb.ToString(), () => { }, 56);
        }

        static void AppendResultLine(StringBuilder sb, string label, List<Person> persons)
        {
            if (persons == null || persons.Count == 0)
                return;
            if (sb.Length > 0)
                sb.Append('\n');
            sb.Append(label).Append('：');
            for (int i = 0; i < persons.Count; i++)
            {
                if (i > 0)
                    sb.Append('、');
                Person p = persons[i];
                sb.Append(p != null ? p.ColorName : "?");
            }
        }
    }
}
