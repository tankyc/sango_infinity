/*
 * 文件名：EventEffectsPerson.cs
 * 描述：武将类事件效果——忠诚、登用、结义、登场、死亡、归属变更
 * 创建日期：2026-09-25
 * 最后修改：2026-09-25
 */

using Newtonsoft.Json.Linq;
using System.Collections.Generic;

namespace Sango.Core.Event
{
    /// <summary>
    /// 把武将忠诚设为指定值（夹在 0..<see cref="Person.MaxLoyalty"/>）。
    /// 注意内部值域是 0~255，玩家界面只显示 0~100（超额部分由显示层截断），
    /// 所以剧情里要表达"死忠"可以直接给 120 / 150 / 250。
    /// </summary>
    [EventEffectMeta("设置武将忠诚", "把忠诚直接设为指定值（建议用 GrowthPlace 键而非写死数字）", "Slot", "Value")]
    public class PersonSetLoyaltyEffect : EventEffectBase
    {
        /// <summary>执行</summary>
        /// <param name="context">上下文</param>
        /// <returns>是否成功</returns>
        public override bool Execute(EventContext context)
        {
            Person person = GetSlot<Person>("Slot", context);
            if (person == null)
            {
                WarnSlotMissing("Slot", GetString("Slot"));
                return false;
            }

            int value = EvalInt("Value", context);
            person.loyalty = Clamp(value, 0, Person.MaxLoyalty);
            Log.Info($"事件：{person.Name} 忠诚设为 {person.loyalty}");
            return true;
        }

        /// <summary>把值夹到区间内</summary>
        /// <param name="value">原值</param>
        /// <param name="min">下限</param>
        /// <param name="max">上限</param>
        /// <returns>夹取结果</returns>
        internal static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }

    /// <summary>增减武将忠诚（结果夹在 0..<see cref="Person.MaxLoyalty"/>）</summary>
    [EventEffectMeta("增减武将忠诚", "在当前忠诚基础上增减，结果夹在 0~255", "Slot", "Value")]
    public class PersonAddLoyaltyEffect : EventEffectBase
    {
        /// <summary>执行</summary>
        /// <param name="context">上下文</param>
        /// <returns>是否成功</returns>
        public override bool Execute(EventContext context)
        {
            Person person = GetSlot<Person>("Slot", context);
            if (person == null)
            {
                WarnSlotMissing("Slot", GetString("Slot"));
                return false;
            }

            int delta = EvalInt("Value", context);
            person.loyalty = PersonSetLoyaltyEffect.Clamp(person.loyalty + delta, 0, Person.MaxLoyalty);
            Log.Info($"事件：{person.Name} 忠诚 {delta:+#;-#;0} → {person.loyalty}");
            return true;
        }
    }

    /// <summary>
    /// 登用武将：让目标加入登用者的势力。
    ///
    /// 走项目既有的 <see cref="Person.BeRecruit"/>，它会一并置忠诚、清在野 / 俘虏名单、
    /// 设置归属城池与势力，因此不要手写这些字段（容易漏项）。
    /// </summary>
    [EventEffectMeta("登用武将", "让目标武将加入指定势力的指定城池（三顾茅庐、招降等）",
        "Slot", "RecruitorSlot", "CitySlot", "ForceSlot")]
    public class PersonRecruitEffect : EventEffectBase
    {
        /// <summary>执行</summary>
        /// <param name="context">上下文</param>
        /// <returns>是否成功</returns>
        public override bool Execute(EventContext context)
        {
            Person target = GetSlot<Person>("Slot", context);
            if (target == null)
            {
                WarnSlotMissing("Slot", GetString("Slot"));
                return false;
            }

            Person recruitor = GetSlot<Person>("RecruitorSlot", context);
            Force force = GetSlot<Force>("ForceSlot", context);
            City city = GetSlot<City>("CitySlot", context);

            // 登用者缺失时用势力君主兜底
            if (recruitor == null && force != null) recruitor = force.mGovernor;
            if (force == null && recruitor != null) force = recruitor.BelongForce;
            if (force == null)
            {
                Log.Warning($"登用 {target.Name} 失败：既没有登用者也没有目标势力");
                return false;
            }

            // 加入城池：优先显式指定，其次登用者所在城，最后势力主城
            if (city == null) city = recruitor != null ? recruitor.BelongCity : null;
            if (city == null) city = force.CapitalCity;
            if (city == null)
            {
                Log.Warning($"登用 {target.Name} 失败：找不到可加入的城池");
                return false;
            }

            target.BeRecruit(recruitor, city);
            Log.Info($"事件：{target.Name} 加入了 {force.Name}（{city.Name}）");
            return true;
        }
    }

    /// <summary>
    /// 武将加入势力（不走登用判定）。
    ///
    /// 与 <see cref="PersonRecruitEffect"/> 的区别：
    ///   · 语义是"剧情直接归顺 / 出山"，不需要指定登用者，也不做登用成功判定；
    ///   · 城池必须属于目标势力（底层 JoinToForce 是"按城的势力归属"写 BelongForce 的），
    ///     传了不属于该势力的城会自动回退到势力主城，避免把人挂到别的势力；
    ///   · 支持可选 Loyalty：不填沿用 BeRecruit 的 80，填了则覆盖。
    ///
    /// 底层仍然复用 <see cref="Person.BeRecruit"/>：它会清在野 / 未发现 / 俘虏名单、
    /// 处理所在部队、写归属城池与势力并补任务，手写这些字段极易漏项。
    /// 三顾茅庐这类"感召出山"、剧情归顺、俘虏释放后转投都适合用它。
    /// </summary>
    [EventEffectMeta("武将加入势力",
        "让武将直接加入指定势力（剧情归顺 / 出山），可选落城与忠诚；不走登用判定",
        "Slot", "ForceSlot", "CitySlot", "Loyalty")]
    public class PersonJoinForceEffect : EventEffectBase
    {
        /// <summary>执行</summary>
        /// <param name="context">上下文</param>
        /// <returns>是否成功</returns>
        public override bool Execute(EventContext context)
        {
            Person person = GetSlot<Person>("Slot", context);
            if (person == null)
            {
                WarnSlotMissing("Slot", GetString("Slot"));
                return false;
            }

            if (person.IsDead)
            {
                Log.Warning($"武将加入势力失败：{person.Name} 已死亡");
                return false;
            }

            Force force = GetSlot<Force>("ForceSlot", context);
            if (force == null)
            {
                Log.Warning($"武将加入势力失败：{person.Name} 的目标势力槽位未绑定");
                return false;
            }

            // BeRecruit 内部用"登用者所在势力"决定归属，因此这里固定传目标势力的君主
            Person inviter = force.mGovernor;
            if (inviter == null)
            {
                Log.Warning($"武将加入势力失败：{force.Name} 没有君主，无法确定归属");
                return false;
            }

            // 城池必须属于目标势力：JoinToForce 是"按城的势力归属"写入 BelongForce 的
            City city = GetSlot<City>("CitySlot", context);
            if (city == null || city.BelongForce != force) city = force.CapitalCity;
            if (city == null)
            {
                Log.Warning($"武将加入势力失败：{force.Name} 找不到可用的城");
                return false;
            }

            // 未登场的人没有归属城与势力，先补一次登场流程，
            // 否则 BeRecruit 里的 BelongCity?.RemovePerson 等清理都会空转
            if (!person.IsValid) person.Appear(city);

            person.BeRecruit(inviter, city);

            person.ClearMission();
            person.CurrentCity = city;
            person.ActionOver = false;
            city.freePersons.Add(person);

            // 忠诚：BeRecruit 固定置 80；剧情需要更高/更低时在这里覆盖
            if (!string.IsNullOrEmpty(GetString("Loyalty")))
            {
                person.loyalty = PersonSetLoyaltyEffect.Clamp(EvalInt("Loyalty", context, person.loyalty), 0, Person.MaxLoyalty);
            }

            Log.Info($"事件：{person.Name} 加入了 {force.Name}（{city.Name}），忠诚 {person.loyalty}");
            return true;
        }
    }

    /// <summary>
    /// 结义：把若干武将结为异姓兄弟（桃园结义）。
    ///
    /// 走项目既有的 <see cref="Person.SwornBrothers"/>，收益由引擎自动生效：
    /// 义兄弟不会掉忠诚、援助攻击概率 50%、兄弟同心加气。
    /// 注意判断"是否同组"一律用 IsBrotherGroupmate（IsBrother 不保证对称）。
    /// </summary>
    [EventEffectMeta("结义", "把多个武将结为异姓兄弟，带来不掉忠/援助/同心加气等收益", "Slots")]
    public class PersonSwornBrothersEffect : EventEffectBase
    {
        /// <summary>执行</summary>
        /// <param name="context">上下文</param>
        /// <returns>是否成功</returns>
        public override bool Execute(EventContext context)
        {
            if (context == null || parameters == null) return false;

            JArray slotKeys = parameters["Slots"] as JArray;
            if (slotKeys == null || slotKeys.Count < 2)
            {
                Log.Warning("结义效果需要至少两个槽位（Slots 数组）");
                return false;
            }

            List<Person> members = new List<Person>();
            for (int i = 0; i < slotKeys.Count; i++)
            {
                string key = slotKeys[i].Value<string>();
                Person person = context.GetSlot<Person>(key);
                if (person == null)
                {
                    Log.Warning($"结义失败：槽位 {key} 未绑定武将");
                    return false;
                }
                if (!members.Contains(person)) members.Add(person);
            }

            if (members.Count < 2)
            {
                Log.Warning("结义失败：有效武将不足两人");
                return false;
            }

            Person.SwornBrothers(members);

            // 用 IsBrotherGroupmate 回读校验（该判定对称，是项目里唯一可靠的"同组"判断）
            bool ok = members[0].IsBrotherGroupmate(members[1]);
            string names = string.Join("、", members.ConvertAll(p => p.Name).ToArray());
            Log.Info($"事件：{names} 结为异姓兄弟（校验{(ok ? "通过" : "失败")}）");
            return ok;
        }
    }

    /// <summary>
    /// 让未登场的武将登场（出现在指定城市，处于在野状态）。
    /// 走 <see cref="Person.Appear"/>，会一并登记城市的在野名单。
    /// </summary>
    [EventEffectMeta("武将登场", "让未登场的武将出现在指定城市（在野状态）", "Slot", "CitySlot")]
    public class PersonAppearEffect : EventEffectBase
    {
        /// <summary>执行</summary>
        /// <param name="context">上下文</param>
        /// <returns>是否成功</returns>
        public override bool Execute(EventContext context)
        {
            Person person = GetSlot<Person>("Slot", context);
            City city = GetSlot<City>("CitySlot", context);

            if (person == null)
            {
                WarnSlotMissing("Slot", GetString("Slot"));
                return false;
            }
            if (city == null)
            {
                WarnSlotMissing("CitySlot", GetString("CitySlot"));
                return false;
            }

            return person.Appear(city);
        }
    }

    /// <summary>
    /// 让武将变为"已发现"。未发现（Invisible）的武将玩家看不到也找不到，
    /// 指定 CitySlot 时按登场处理（落到该城的在野名单）。
    /// </summary>
    [EventEffectMeta("发现武将", "把未发现的武将变为可见；给了 CitySlot 就落到该城在野名单", "Slot", "CitySlot")]
    public class PersonSetVisibleEffect : EventEffectBase
    {
        /// <summary>执行</summary>
        /// <param name="context">上下文</param>
        /// <returns>是否成功</returns>
        public override bool Execute(EventContext context)
        {
            Person person = GetSlot<Person>("Slot", context);
            if (person == null)
            {
                WarnSlotMissing("Slot", GetString("Slot"));
                return false;
            }

            City city = GetSlot<City>("CitySlot", context);
            if (city != null && !person.IsValid)
                return person.Appear(city);

            if (person.Invisible)
            {
                // 未发现 → 在野：走治理入口，保证无主武将没有户口（BelongCity 为空），
                // 位置只记 CurrentCity 并登记到该城在野名册；原先直接写 state 会留下户口/名册分裂。
                PersonStateSystem.LeaveToWild(person, city ?? person.CurrentCity, PersonChangeReason.Appeared);
                Log.Info($"事件：{person.Name} 已被发现");
            }
            return true;
        }
    }

    /// <summary>处决武将（斩首 / 赐死），并广播处决事件</summary>
    [EventEffectMeta("处决武将", "斩杀或赐死目标武将，会广播 OnPersonExecute", "Slot", "KillerSlot")]
    public class PersonExecuteEffect : EventEffectBase
    {
        /// <summary>执行</summary>
        /// <param name="context">上下文</param>
        /// <returns>是否成功</returns>
        public override bool Execute(EventContext context)
        {
            Person person = GetSlot<Person>("Slot", context);
            if (person == null)
            {
                WarnSlotMissing("Slot", GetString("Slot"));
                return false;
            }

            Person killer = GetSlot<Person>("KillerSlot", context);
            Force killerForce = killer != null ? killer.BelongForce : null;

            // 处决：死因 Execute，播报由 OnPersonExecute 负责（避免死亡事件再播一条）
            person.Dead(PersonDeathCause.Execute);
            GameEvent.OnPersonExecute?.Invoke(person, killerForce);
            Log.Info($"事件：{person.Name} 被处决");
            return true;
        }
    }

    /// <summary>
    /// 武将死亡（非处决）。
    /// Cause 区分死法（Battle / Illness / Suicide / Assassinate），
    /// 注意引擎目前尚未按 Cause 区分后果，事件可用台词自行表现。
    /// </summary>
    [EventEffectMeta("武将死亡", "让武将死亡；Cause 表示死法（战死/病逝/自刎/遇刺）", "Slot", "Cause")]
    public class PersonDieEffect : EventEffectBase
    {
        /// <summary>执行</summary>
        /// <param name="context">上下文</param>
        /// <returns>是否成功</returns>
        public override bool Execute(EventContext context)
        {
            Person person = GetSlot<Person>("Slot", context);
            if (person == null)
            {
                WarnSlotMissing("Slot", GetString("Slot"));
                return false;
            }

            // 死因透传给死亡事件：Battle / Illness / Suicide / Assassinate / Natural
            //（存量事件里配的 Illness 与 Natural 都按"病逝"播报，见 PlayerMessage.OnPersonDied）
            string cause = GetString("Cause", PersonDeathCause.Natural);
            person.Dead(cause);
            Log.Info($"事件：{person.Name} 死亡（{cause}）");
            return true;
        }
    }

    /// <summary>释放武将（解除俘虏身份，回到原势力或成为在野）</summary>
    [EventEffectMeta("释放武将", "解除目标武将的俘虏身份", "Slot")]
    public class PersonReleaseEffect : EventEffectBase
    {
        /// <summary>执行</summary>
        /// <param name="context">上下文</param>
        /// <returns>是否成功</returns>
        public override bool Execute(EventContext context)
        {
            Person person = GetSlot<Person>("Slot", context);
            if (person == null)
            {
                WarnSlotMissing("Slot", GetString("Slot"));
                return false;
            }

            Force releaseForce = GetSlot<Force>("ForceSlot", context);
            if (releaseForce == null) releaseForce = person.BelongForce;

            // 与 PersonRecruit.ReleaseTarget 同一动作：俘虏走 Release；在籍回所属城；在野/未发现无户口无需处理
            if (person.IsPrisoner)
                PersonStateSystem.Release(person, person.CurrentCity);
            else if (person.IsValid && !person.IsWild && !person.Invisible)
                PersonStateSystem.ReturnHome(person);
            GameEvent.OnPersonRelease?.Invoke(person, releaseForce);
            Log.Info($"事件：{person.Name} 被释放");
            return true;
        }
    }

    /// <summary>让武将下野（脱离势力，落到所在城的在野名单）</summary>
    [EventEffectMeta("武将下野", "让武将脱离势力成为在野", "Slot")]
    public class PersonLeaveToWildEffect : EventEffectBase
    {
        /// <summary>执行</summary>
        /// <param name="context">上下文</param>
        /// <returns>是否成功</returns>
        public override bool Execute(EventContext context)
        {
            Person person = GetSlot<Person>("Slot", context);
            if (person == null)
            {
                WarnSlotMissing("Slot", GetString("Slot"));
                return false;
            }

            person.LeaveToWild();
            return true;
        }
    }

    /// <summary>把武将迁移到指定城市（在城内待命）</summary>
    [EventEffectMeta("武将迁城", "把武将调到指定城市", "Slot", "CitySlot")]
    public class PersonChangeCurrentCityEffect : EventEffectBase
    {
        /// <summary>执行</summary>
        /// <param name="context">上下文</param>
        /// <returns>是否成功</returns>
        public override bool Execute(EventContext context)
        {
            Person person = GetSlot<Person>("Slot", context);
            City city = GetSlot<City>("CitySlot", context);

            if (person == null)
            {
                WarnSlotMissing("Slot", GetString("Slot"));
                return false;
            }
            if (city == null)
            {
                WarnSlotMissing("CitySlot", GetString("CitySlot"));
                return false;
            }

            // 【户口治理】迁城按身份分流，不能一律只改 CurrentCity：
            //   · 俘虏 → ToCaptive（改关押点、进俘虏名册）；
            //   · 在野 / 未发现 → 无户口，只改所在地并把在野/未发现名册随人迁移；
            //   · 在籍 → MoveToCity（迁户口 + 入城归位）。
            if (person.IsPrisoner)
            {
                PersonStateSystem.ToCaptive(person, city, PersonChangeReason.Moved);
            }
            else if (person.IsWild || person.Invisible)
            {
                City old = person.CurrentCity;
                if (old != null && old != city)
                {
                    old.RemoveWildPerson(person);
                    old.RemoveInvisiblePerson(person);
                }
                person.ChangeCurrentCity(city);
                if (person.IsWild)
                    city.AddWildPerson(person);
                else
                    city.AddInvisiblePerson(person);
            }
            else if (person.IsValid)
            {
                PersonStateSystem.MoveToCity(person, city, PersonChangeReason.Moved);
            }
            else
            {
                person.ChangeCurrentCity(city);
            }
            Log.Info($"事件：{person.Name} 迁往 {city.Name}");
            return true;
        }
    }

    /// <summary>给武将加功绩</summary>
    [EventEffectMeta("武将加功绩", "给武将增加功绩（数值建议走 GainPlace 键）", "Slot", "Value")]
    public class PersonAddMeritEffect : EventEffectBase
    {
        /// <summary>执行</summary>
        /// <param name="context">上下文</param>
        /// <returns>是否成功</returns>
        public override bool Execute(EventContext context)
        {
            Person person = GetSlot<Person>("Slot", context);
            if (person == null)
            {
                WarnSlotMissing("Slot", GetString("Slot"));
                return false;
            }

            int value = EvalInt("Value", context);
            if (value == 0) return true;

            person.GainMerit(value);
            Log.Info($"事件：{person.Name} 功绩 +{value}");
            return true;
        }
    }

    /// <summary>给武将加武将经验</summary>
    [EventEffectMeta("武将加经验", "给武将增加武将经验（数值建议走 GainPlace 键）", "Slot", "Value")]
    public class PersonAddExpEffect : EventEffectBase
    {
        /// <summary>执行</summary>
        /// <param name="context">上下文</param>
        /// <returns>是否成功</returns>
        public override bool Execute(EventContext context)
        {
            Person person = GetSlot<Person>("Slot", context);
            if (person == null)
            {
                WarnSlotMissing("Slot", GetString("Slot"));
                return false;
            }

            int value = EvalInt("Value", context);
            if (value == 0) return true;

            person.GainExp(value);
            Log.Info($"事件：{person.Name} 武将经验 +{value}");
            return true;
        }
    }

    /// <summary>武将类效果的批量注册入口</summary>
    public static class EventEffectsPerson
    {
        /// <summary>注册本文件内的全部效果</summary>
        public static void RegisterAll()
        {
            EventEffectBase.Register("PersonSetLoyalty", EventEffectBase.CreateHandle<PersonSetLoyaltyEffect>);
            EventEffectBase.Register("PersonAddLoyalty", EventEffectBase.CreateHandle<PersonAddLoyaltyEffect>);
            EventEffectBase.Register("PersonRecruit", EventEffectBase.CreateHandle<PersonRecruitEffect>);
            // 武将加入势力（剧情归顺 / 出山，不走登用判定）
            EventEffectBase.Register("PersonJoinForce", EventEffectBase.CreateHandle<PersonJoinForceEffect>);
            EventEffectBase.Register("PersonSwornBrothers", EventEffectBase.CreateHandle<PersonSwornBrothersEffect>);
            EventEffectBase.Register("PersonAppear", EventEffectBase.CreateHandle<PersonAppearEffect>);
            EventEffectBase.Register("PersonSetVisible", EventEffectBase.CreateHandle<PersonSetVisibleEffect>);
            EventEffectBase.Register("PersonExecute", EventEffectBase.CreateHandle<PersonExecuteEffect>);
            EventEffectBase.Register("PersonDie", EventEffectBase.CreateHandle<PersonDieEffect>);
            EventEffectBase.Register("PersonRelease", EventEffectBase.CreateHandle<PersonReleaseEffect>);
            EventEffectBase.Register("PersonLeaveToWild", EventEffectBase.CreateHandle<PersonLeaveToWildEffect>);
            EventEffectBase.Register("PersonChangeCurrentCity", EventEffectBase.CreateHandle<PersonChangeCurrentCityEffect>);
            EventEffectBase.Register("PersonAddMerit", EventEffectBase.CreateHandle<PersonAddMeritEffect>);
            EventEffectBase.Register("PersonAddExp", EventEffectBase.CreateHandle<PersonAddExpEffect>);
        }
    }
}
