using System.Collections.Generic;

namespace Sango.Core.Player
{
    [GameSystem]
    public class CityRecruit : CityBaseSystem
    {
        public string customTargetTitleName;
        public string customActionTitleName;
        public List<ObjectSortTitle> customTargetTitleList;
        public List<ObjectSortTitle> customActionTitleList;
        public List<Person> targetList = new List<Person>();
        public List<Person> target = new List<Person>();
        public List<Person> counsellorRecommendList = new List<Person>();

        public CityRecruit()
        {

            customTargetTitleName = "登庸";
            customTitleName = customTargetTitleName;
            customActionTitleName = "执行武将";

            customMenuName = "人事/登庸武将";
            customMenuOrder = 2300;
            windowName = "window_city_recruit";

            customActionTitleList = new List<ObjectSortTitle>()
            {
                PersonSortFunction.SortByName,
                PersonSortFunction.GetSortByRecruitRecommend(counsellorRecommendList),
                PersonSortFunction.SortByGlamour,
            };

        }
        protected override bool MenuCanShow()
        {
            return TargetCity.IsCityBase();
        }
        public override bool IsValid
        {
            get
            {
                if (TargetCity.freePersons.Count <= 0)
                    return false;
                if (TargetCity.BelongCorps.ActionPoint < TargetCity.GetJobCostAP(CityJobType.RecruitPerson))
                    return false;
                // 必须存在可登庸目标。
                // 对齐原版 can_employ_command 的 `get_employable_person_list(self).size()` 判定
                // （s11_sys_person_order_personnel.cpp:725）—— 原实现漏了这条，
                // 全地图没人可登用时按钮仍亮，点进去是空列表。
                return HasEmployableTarget();
            }
        }

        /// <inheritdoc/>
        public override string GetInvalidReason(City city)
        {
            if (city != null)
                TargetCity = city;
            if (TargetCity.freePersons.Count <= 0)
                return "无空闲武将";
            // 与 IsValid 同源：走本城口径（人才府可减半）
            if (TargetCity.BelongCorps.ActionPoint < TargetCity.GetJobCostAP(CityJobType.RecruitPerson))
                return "行动力不足";
            if (!HasEmployableTarget())
                return "无可登用对象";
            return null;
        }

        /// <summary>
        /// 是否存在可登庸目标（与 OnEnter 填充候选池的口径完全一致）。
        /// </summary>
        /// <returns>存在返回 true</returns>
        bool HasEmployableTarget()
        {
            List<Person> buffer = new List<Person>();
            CollectTargets(buffer);
            return buffer.Count > 0;
        }

        /// <summary>
        /// 收集登庸候选。
        ///
        /// 口径：
        ///   · 他势力城：该城全部武将里排除 君主 / 俘虏 / 被本势力禁止仕官者；
        ///   · 他势力城：在野武将（排除禁仕官）；
        ///   · 本势力城：在野武将 + 俘虏。
        /// <see cref="IsValid"/> 与 <see cref="OnEnter"/> 共用本方法，避免两处口径分叉。
        /// </summary>
        /// <param name="dest">输出列表</param>
        void CollectTargets(List<Person> dest)
        {
            if (dest == null || TargetCity == null || TargetCity.BelongForce == null || Scenario.Cur == null)
                return;

            Force force = TargetCity.BelongForce;

            // 【按人去重】候选同时来自"在籍名册（allPersons）"与"在野名册（wildPersons）"，
            // 这两份名册历史上出现过重叠（同一人因迁城 / 下野 / 读档重登记同时挂在两处，
            // 甚至同时挂在两座城），曾导致登庸候选列表里同一个人出现两行。
            // 名册的写入侧已在 City.AddWildPerson 收口，这里再按 Person 去重兜底，
            // 保证"界面所见即一个目标一行"。
            HashSet<Person> seen = new HashSet<Person>();

            Scenario.Cur.citySet.ForEach(x =>
            {
                if (x == null || !x.IsAlive)
                    return;

                if (!x.IsSameForce(TargetCity))
                {
                    x.allPersons.ForEach(y =>
                    {
                        // 【禁止仕官】半年内被本势力拒绝过的人不进候选（对应 Open311 banned_kunshu）
                        // 【新增】排除事件/NPC/异族，以及已在部队中的敌将
                        // —— 对齐 can_employ 的 `is_event() or is_iminzoku() or is_bandit()` 与 `is_unitize()`
                        if (y.state == (int)PersonStateType.Governor
                            || y.state == (int)PersonStateType.Prisoner)
                            return;
                        if (y.IsBannedFrom(force) || y.IsSpecialPerson)
                            return;
                        if (y.mBelongTroop != null)
                            return;
                        if (seen.Add(y))
                            dest.Add(y);
                    });
                    x.wildPersons.ForEach(y =>
                    {
                        // 【君主不可登用】原版候选身份里没有 Mibun_Kunshu
                        // （get_employable_person_list 的 else 分支直接 continue，
                        //   s11_sys_person_order_personnel.cpp:904-954）。
                        // 这里按"界面显示的身份"拦：玩家看到是君主就不该出现在登庸列表；
                        // 势力灭亡后君主会下野（state → Unemployed），届时才重新进入候选。
                        if (y.state == (int)PersonStateType.Governor)
                            return;
                        if (y.IsBannedFrom(force) || y.IsSpecialPerson)
                            return;
                        if (seen.Add(y))
                            dest.Add(y);
                    });
                }
                else
                {
                    x.wildPersons.ForEach(y =>
                    {
                        // 【君主不可登用】同上；在野名册里出现君主属于脏数据，同样不进候选
                        if (y.state == (int)PersonStateType.Governor)
                            return;
                        if (y.IsBannedFrom(force) || y.IsSpecialPerson)
                            return;
                        if (seen.Add(y))
                            dest.Add(y);
                    });
                    x.captiveList.ForEach(y =>
                    {
                        // 【君主不可登用】旧实现漏了这条：allPersons 分支排除了君主，
                        // 但俘虏名单没有 —— 势力灭亡后成为俘虏的君主（state 仍可能是 Governor）
                        // 会从这里进入登庸候选，界面显示"君主"却可选可登用，即用户反馈的错乱。
                        if (y == null || y.state == (int)PersonStateType.Governor)
                            return;
                        if (!y.IsSpecialPerson && seen.Add(y))
                            dest.Add(y);
                    });
                }
            });
        }

        public override void OnEnter()
        {
            personList.Clear();
            target.Clear();
            counsellorRecommendList.Clear();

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
            // 与 IsValid 的"是否存在可登庸目标"共用同一份收集逻辑
            CollectTargets(targetList);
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

            if (customActionTitleList == null)
            {
                customActionTitleList = new List<ObjectSortTitle>()
                {
                    PersonSortFunction.SortByName,
                    PersonSortFunction.GetSortByRecruitRecommend(counsellorRecommendList),
                    PersonSortFunction.SortByGlamour,
                };
            }

            Window.Instance.Open(windowName);
        }
        public override void OnDestroy()
        {
            Window.Instance.Close(windowName);
        }

        public void SetTarget(List<Person> target)
        {
            if (target.Count == 0)
                return;

            this.target = target;
            personList.Clear();

            if (target.Count > 0)
            {
                counsellorRecommendList.Clear();

                // 【军师承诺门槛】军师只举荐"预估登庸成功率 ≥ 自身智力"的执行武将
                // （口径与城略 / 计略的军师举荐一致，见 ForceAI.GetCounsellorConfidenceThreshold）：
                // 智力 100 的军师只推荐必成的人选，智力 70 的军师连七成把握的也敢推；
                // 军师不在位时退回 30（旧实现的固定阈值）。
                // 旧实现把阈值写死成 30，与军师智力完全无关，智力 100 的军师也会推荐三成把握的人。
                int threshold = ForceAI.GetCounsellorConfidenceThreshold(TargetCity.BelongForce);

                Person recruter = null;
                int lastPro = 0;
                for (int i = 0; i < TargetCity.freePersons.Count; i++)
                {
                    Person person = TargetCity.freePersons[i];
                    int probability = GameFormula.Instance.RecruitPersonProbability(person, target[0], Person.ResolveRecruitType(target[0]));
                    if (probability < threshold)
                        continue;

                    // 达标者全部进"军师推荐"列（界面据此显示 ○），默认执行武将取概率最高者
                    counsellorRecommendList.Add(person);
                    if (probability > lastPro)
                    {
                        lastPro = probability;
                        recruter = person;
                    }
                }

                if (recruter != null)
                    personList.Add(recruter);
            }
        }

        public override void DoJob()
        {
            if (target.Count <= 0)
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay,
                    "请先选择要登庸的对象。", () => { }, TargetCity.BelongForce.mCounsellor);
                return;
            }

            if (personList.Count <= 0)
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay,
                    "如今并无适合担任此任务的人选。", () => { }, TargetCity.BelongForce.mCounsellor);
                return;
            }

            // 用 out dispatched 区分三种结果，保证任何情况都有正确提示：
            //   · dispatched=false            → 前置校验未通过（禁仕官 / 目标无城 / 执行者不在空闲名册等），
            //                                   旧实现把它当成"异城出使"，误弹"交给我吧"；
            //   · dispatched=true, immediate=true  → 同城就地结算，结果由 CityRecruitPersonEvent 播报；
            //   · dispatched=true, immediate=false → 异城出使，任务已派发。
            bool immediate = TargetCity.JobRecruitPerson(personList[0], target[0], out bool dispatched);
            if (!dispatched)
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay,
                    $"很遗憾，\n无法执行对{target[0].ColorName}的登庸。",
                    () => { Done(); }, personList[0]);
                return;
            }

            if (!immediate)
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay, $"交给我吧", () =>
                {
                    // 暂时直接招募
                    Done();

                }, personList[0]);
                return;
            }

            // 同城：结算已完成，演出会提示"成功招募了X" / "未能招募到X"
            Done();
        }

    }
}
