/*
 * 文件名：GameFormula.cs
 * 描述：游戏公式类，包含游戏中使用的各种计算公式
 * 创建日期：2026-03-27
 * 最后修改：2026-03-27
 */

using System;

namespace Sango.Core
{
    /// <summary>
    /// 游戏公式类，包含游戏中使用的各种计算公式
    /// 如招募概率、伤害计算、成功率计算等
    /// </summary>
    public class GameFormula
    {
        /// <summary>
        /// 单例实例
        /// </summary>
        private static GameFormula _instance = new GameFormula();

        /// <summary>
        /// 获取或设置单例实例
        /// </summary>
        public static GameFormula Instance
        {
            set { _instance = value; }
            get { return _instance; }
        }

        /// <summary>
        /// 目标武将和可执行武将間是否有特殊关系
        /// 返回是否有特殊关系，是否登用成功
        /// </summary>
        /// <param name="actor"></param>
        /// <param name="target"></param>
        /// <param name="type">0,正常招募 1,俘虏招募 2.破城招募</param>
        /// <param name="probability"></param>
        /// <returns></returns>
        public virtual bool RecruitPersonProbabilityByRelationship(Person actor, Person target, int type, out int probability)
        {
            if (RecruitPersonProbabilityByRelationshipOverride != null)
                return RecruitPersonProbabilityByRelationshipOverride(actor, target, type, out probability);

            probability = 0;
            if (!target.IsAlive || !actor.IsAlive) return true;

            bool target_is_returnable = target.BelongForce != null;
            //目标武将势力消灭
            if (type == (int)PersonRecruitType.OnForceFall)
                target_is_returnable = false;

            //执行武将沒有君主时总是失敗
            if (actor.BelongForce == null) return true;

            // 当目标武将的禁止仕官君主是执行武将君主时，总是失敗
            if (target.bannedForceId == actor.BelongForce.Id)
                return true;

            //目标武将是君主时，总是失敗
            if (target_is_returnable && target == target.BelongForce.mGovernor)
                return true;

            //目标武将有义兄弟
            if (target.BrotherList != null)
            {
                for (int i = 0; i < target.BrotherList.Count; i++)
                {
                    // 目标武将与义兄弟在同一势力时，总是失敗
                    Person brother = target.BrotherList[i];
                    if (target_is_returnable && brother.BelongForce == target.BelongForce)
                        return true;

                    // 目标武将与执行武将是义兄弟或与执行武将君主时义兄弟时，总是成功
                    if (brother == actor || brother == actor.BelongForce.mGovernor)
                    {
                        probability = 100;
                        return true;
                    }
                    else if (brother.BelongForce != null && brother.BelongForce == actor.BelongForce)
                    {
                        probability = 100;
                        return true;
                    }
                    //目标武将的义兄弟属於执行武将以外势力时，总是失敗
                    else if (brother.BelongForce != null && brother.BelongForce != actor.BelongForce)
                        return true;

                }
            }

            //目标武将有配偶
            if (target.SpouseList != null)
            {
                for (int i = 0; i < target.SpouseList.Count; i++)
                {
                    // 目标武将与配偶在同一势力时，总是失敗
                    Person spouse = target.SpouseList[i];
                    if (target_is_returnable && spouse.BelongForce == target.BelongForce)
                        return true;
                    //目标武将的配偶属於执行武将以外势力时，总是失敗
                    else if (spouse.BelongForce != null && spouse.BelongForce != actor.BelongForce)
                        return true;
                    //目标武将与执行武将是配偶或与执行武将君主时配偶时，总是成功
                    else if (spouse == actor || spouse == actor.BelongForce.mGovernor)
                    {
                        probability = 100;
                        return true;
                    }
                    //目标武将的配偶在执行武将势力时，总是成功
                    else if (spouse.BelongForce != null && spouse.BelongForce == actor.BelongForce)
                    {
                        probability = 100;
                        return true;
                    }
                }
            }

            //目标武将有厌恶武将
            if (target.HatePersonList != null)
            {
                for (int i = 0; i < target.HatePersonList.Count; i++)
                {
                    // 目标武将的厌恶武将是执行武将时，总是失敗
                    Person person = target.HatePersonList[i];
                    if (person == actor)
                        return true;
                    //目标武将的厌恶武将是执行武将的君主时，总是失敗
                    else if (person == actor.BelongForce.mGovernor)
                        return true;
                }
            }


            //目标武将有亲爱武将
            if (target.LikePersonList != null)
            {
                // 普通登用时"忠诚 + 义理 ≥ 门槛"的必失败判定在原版里位于亲爱判定之前
                // （s11_sys_scen_person.cpp:2325 → :2344），所以亲爱执行武将/其君主也不能越过这道门槛。
                bool blockedByLoyalty = type == (int)PersonRecruitType.Normal
                    && target.loyalty + CityStateSystem.GetGiri(target) >= Scenario.Cur.Variables.recruitableLine;

                for (int i = 0; i < target.LikePersonList.Count; i++)
                {
                    Person person = target.LikePersonList[i];

                    // 目标武将亲爱执行武将：
                    //   · 普通登用 → 必定成功（s11_sys_scen_person.cpp:2343-2348）
                    //   · 俘虏处置 → 原版没有这一条（:2371-2376 只认"亲爱执行武将的君主"），跳过
                    if (person == actor)
                    {
                        if (type == (int)PersonRecruitType.Normal)
                        {
                            if (blockedByLoyalty)
                                return true;
                            probability = 100;
                            return true;
                        }
                        // 执行武将本人就是君主时，非普通口径仍有"亲爱执行武将的君主 → 成功"这一条（:2371-2376）
                        if (actor == actor.BelongForce.mGovernor)
                        {
                            probability = 100;
                            return true;
                        }
                        continue;
                    }
                    //目标武将的亲爱武将是自己的君主时，总是失敗（:2339-2342 / :2364-2370）
                    if (target_is_returnable && target.BelongForce != null && person == target.BelongForce.mGovernor)
                        return true;
                    //目标武将的亲爱武将是执行武将的君主时，总是成功（:2344-2348 / :2371-2376）
                    if (person == actor.BelongForce.mGovernor)
                    {
                        if (blockedByLoyalty)
                            return true;
                        probability = 100;
                        return true;
                    }
                }
            }

            return false;

        }
        public delegate bool RecruitPersonProbabilityByRelationshipCall(Person actor, Person target, int type, out int probability);
        public static RecruitPersonProbabilityByRelationshipCall RecruitPersonProbabilityByRelationshipOverride;

        /// <summary>
        /// 获取招募概率
        /// </summary>
        /// <param name="actor"></param>
        /// <param name="target"></param>
        /// <param name="type"></param>
        /// <returns></returns>
        public virtual int RecruitPersonProbability(Person actor, Person target, int type)
        {
            if (RecruitPersonProbabilityOverride != null)
                return RecruitPersonProbabilityOverride(actor, target, type);

            if (!target.IsAlive || !actor.IsAlive) return 0;

            //执行武将沒有君主时总是失敗
            if (actor.BelongForce == null) return 0;


            ScenarioVariables variables = Scenario.Cur.Variables;
            int playerAdd = actor.IsPlayer ? variables.playerRecruitAdd : 0;

            //检测是否有特殊关系
            if (RecruitPersonProbabilityByRelationship(actor, target, type, out int p))
            {
                // 关系判定命中即"必定成功 / 必定失败"，p = 0 表示必失败：
                // 不能把玩家加成叠到必失败上（否则会变成 playerRecruitAdd% 成功）。
                if (p <= 0)
                    return 0;
                return p + playerAdd > 100 ? 100 : p + playerAdd;
            }

            int loyalty = target.loyalty;
            // 灭国招降：忠诚按不超过 70 参与计算 —— 对齐原版 `if (type == Touyou_HoryouShoguu_Ruined) loyalty = min(loyalty, 70)`
            if (type == (int)PersonRecruitType.OnForceFall && loyalty > 70)
                loyalty = 70;

            // 【义理档位换算】原版公式里的 `giri` 是 GiriEnum（Giri_Worst=0 ~ Giri_Best=4，
            // s11_enum_scen.h:354-361），本项目 `Argumentation.kind / loyaltyAdd` 是 1~5，
            // 必须先减 1 才能进公式（全项目惯例见 CityStateSystem.GetGiri）。
            // 旧实现直接把 loyaltyAdd 当 giri 用，四处都多算 1 档：
            //   · 忠诚惩罚 `5*loyalty*(giri+18)/100` 约多扣 4~5 点
            //   · 随机项 `rand_int(5-giri)` 上限少 1
            //   · 俘虏系数 `15-2*giri` 少 2（成功率最多低 20%）
            //   · 登用门槛 `loyalty+giri>=96` 等效变成 94
            int targetGiri = CityStateSystem.GetGiri(target);

            if (type == (int)PersonRecruitType.Normal)
            {
                // 普通招募武将
                loyalty = target.IsWild ? 0 : target.loyalty;
                // 目标忠诚 + 义理 ≥ 门槛 → 必定失败（s11_sys_scen_person.cpp:2325-2326，门槛 96）
                if (loyalty + targetGiri >= variables.recruitableLine)
                    return 0;
            }

            // 

            Argumentation ArgumentationId = target.mArgumentation;

            Person actorGovernor = actor.BelongForce.mGovernor;
            Person targetGovernor = null;
            if (target.BelongForce != null && type != (int)PersonRecruitType.OnForceFall)
                targetGovernor = target.BelongForce.mGovernor;

            int compatibility = variables.recruitBaseCompatibility;
            //目标武将在野或是已灭亡势力的俘虏
            if (target.IsWild || type == (int)PersonRecruitType.OnForceFall)
            {
                // 对齐原版（s11_sys_scen_person.cpp:2209-2210）：
                // 在野或已灭势力的俘虏，忠诚按固定值参与计算 —— 简单难度 60，其它难度 70。
                loyalty = variables.difficulty == 0 ? 60 : variables.recruitWildLoyaltyBase;
                if (!target.IsPrisoner)
                    //义理_普通
                    ArgumentationId = Scenario.Cur.GetObject<Argumentation>(variables.recruitDefaultArgumentationId);
            }
            // 获取目标相性与君主的距离
            else
            {
                if (targetGovernor != null)
                    compatibility = target.CompatibilityDistance(targetGovernor);
            }

            // 公式内统一使用 0~4 的 giri：
            //   · 在野武将的义理固定为"普通"（原版 `giri = target->is_zaiya() ? Giri_Normal : target->get_giri()`，
            //     s11_sys_scen_person.cpp:2215；Giri_Normal = 2）
            //   · 其它情况取目标自身义理
            // 这里以已经替换过的 ArgumentationId 为准，避免"在野却用本人义理"的偏差。
            int giri = ArgumentationId != null ? ArgumentationId.kind - 1 : 2;
            if (giri < 0) giri = 0;
            else if (giri > 4) giri = 4;

            int n = variables.recruitBaseSuccessRate + (compatibility - target.CompatibilityDistance(actorGovernor)) * variables.recruitCompatibilityFactorNumerator / variables.recruitCompatibilityFactorDenominator;
            n -= (giri + variables.recruitLoyaltyInfluenceBase) * loyalty * variables.recruitLoyaltyInfluenceNumerator / variables.recruitLoyaltyInfluenceDenominator;
            n += Math.Max(actor.Glamour, variables.recruitMinGlamour) * variables.recruitGlamourFactorNumerator / variables.recruitGlamourFactorDenominator;
            n -= target.IsLike(targetGovernor) ? variables.recruitLikePersonInfluence : 0;
            n -= target.IsParentchild(targetGovernor) ? variables.recruitParentChildInfluence : 0;
            n += target.IsHate(targetGovernor) ? variables.recruitHatePersonInfluence : 0;
            n += target.IsPrisoner ? variables.recruitPrisonerInfluence : 0;
            // 随机浮动 —— 原版 `rand_int(Giri_Max - giri)`，即 0..(Giri_Max-giri-1)（s11_sys_scen_person.cpp:2222）
            n += GameRandom.Range(0, Math.Max(0, variables.recruitRandomMax - giri));

            // 【已删除】原实现还有两项原版不存在的加成：
            //   · `target.wildTurnCount * 3`（在野每回合 +3%）
            //   · `actorGovernor.Glamour / recruitGovernorGlamourFactor`（君主魅力）
            // 原版 get_normal_persuasion_chance 只取执行者本人的魅力（`actor.get_charisma`），
            // 也没有在野回合累积项，故一并移除。
            n = Math.Max(n, 0);

            // 第一次发现,成功率加成;
            if (type == 3)
                n += variables.recruitFirstDiscoveryBonus;

            // 【性格】俘虏处置：招降俘虏 / 破城招降时的性格修正
            //（type != 0 表示非正常招募，即俘虏招降或破城招降）
            if (type != 0 && actor.mPersonality != null)
                n += actor.mPersonality.captiveDealAdd;

            // 俘虏处置的义理系数（原版 `giri_coef`，s11_sys_scen_person.cpp:2395-2398）：
            //   普通登用 = 10（即不缩放）；俘虏口径 = min(15 - giri*2, 10)
            int giriCoef = variables.recruitBaseGiri;
            if (type != 0)
                giriCoef = Math.Min(variables.recruitMaxGiri - giri * variables.recruitGiriLoyaltyFactor, variables.recruitBaseGiri);
            n = System.Math.Min(n * giriCoef / variables.recruitBaseGiri, 100);

            int finalRate = n + playerAdd;

            // 【成功率询问】伯乐 / 蜀相 / 论客 等人事类特技在这里做增量修正。
            // 无订阅者时零开销；RecruitPersonProbabilityOverride 在函数开头已短路返回，
            // 走 Override 的路径不会经过这里，两者互不干扰。
            if (GameEvent.OnPersonRecruitProbability != null)
            {
                Tools.OverrideData<int> rateData = Tools.OverrideData<int>.Create(finalRate);
                GameEvent.OnPersonRecruitProbability.Invoke(actor, target, type, rateData);
                finalRate = rateData.ValueAndRecycle;
                // 概率必须落在 0-100：特技加成不该把"必定失败"变成负数，也不该溢出
                if (finalRate < 0) finalRate = 0;
                else if (finalRate > 100) finalRate = 100;
            }

            return finalRate;
        }
        public delegate int RecruitPersonProbabilityCall(Person actor, Person target, int type);
        public static RecruitPersonProbabilityCall RecruitPersonProbabilityOverride;

        /// <summary>
        /// 计算武将的逃跑概率(城池)
        /// </summary>
        /// <param name="person"></param>
        /// <param name="city"></param>
        /// <param name="scenario"></param>
        /// <returns></returns>
        public virtual int PersonEscapeProbablility_InCity(Person person, City city, Scenario scenario)
        {
            if (PersonEscapeProbablility_InCityOverride != null)
            {
                return PersonEscapeProbablility_InCityOverride(person, city, scenario);
            }

            ScenarioVariables variables = scenario.Variables;
            int escapeChance = variables.baseEscapeProbabllity + variables.baseEscapeProbablilityAddByTurn * person.missionCounter;

            // 如果在城市中，逃跑概率减少
            escapeChance -= variables.escapeCityReduction;

            // 【性格】叛乱风险：不安分的性格更容易伺机越狱，安定的性格则相反
            if (person.mPersonality != null)
                escapeChance += person.mPersonality.revoltRiskAdd;

            if (escapeChance < 0) escapeChance = 0;
            if (escapeChance > variables.escapeMaxProbability) escapeChance = variables.escapeMaxProbability;

            return escapeChance;
        }
        public delegate int PersonEscapeProbablility_InCityCall(Person person, City city, Scenario scenario);
        public static PersonEscapeProbablility_InCityCall PersonEscapeProbablility_InCityOverride;

        /// <summary>
        /// 计算武将的逃跑概率(部队里)
        /// </summary>
        /// <param name="person"></param>
        /// <param name="city"></param>
        /// <param name="scenario"></param>
        /// <returns></returns>
        public virtual int PersonEscapeProbablility_InTroop(Person person, Troop troop, Scenario scenario)
        {
            if (PersonEscapeProbablility_InTroopOverride != null)
            {
                return PersonEscapeProbablility_InTroopOverride(person, troop, scenario);
            }
            ScenarioVariables variables = scenario.Variables;
            int escapeChance = variables.baseEscapeProbabllity + variables.baseEscapeProbablilityAddByTurn * person.missionCounter;

            // 如果在队伍中，逃跑概率增加
            escapeChance += variables.escapeTroopIncrease; 

            // 确保逃跑概率在合理范围内
            if (escapeChance < 0) escapeChance = 0;
            if (escapeChance > variables.escapeMaxProbability) escapeChance = variables.escapeMaxProbability;

            //TODO: 其他影响越狱的概率
            return escapeChance;
        }
        public delegate int PersonEscapeProbablility_InTroopCall(Person person, Troop troop, Scenario scenario);
        public static PersonEscapeProbablility_InTroopCall PersonEscapeProbablility_InTroopOverride;


        
    }

}
