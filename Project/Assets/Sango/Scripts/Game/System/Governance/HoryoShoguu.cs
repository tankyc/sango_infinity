using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>
    /// 俘虏处置上下文。
    ///
    /// · 据点陷落
    /// · 部队击破
    /// 两者只在"登用落点 / 收押去处 / 可用资金"上不同，六道闸门的顺序与公式完全一致。
    /// 本项目把差异收进委托，把顺序与公式收进 <see cref="HoryoShoguu"/>，
    /// 避免两条路径各写一份判定后逐渐漂移（原先部队击破路径就只有"登用 / 收押"两步）。
    /// </summary>
    public class HoryoShoguuContext
    {
        /// <summary>裁决方势力</summary>
        public Force ByForce;
        /// <summary>裁决方君主；为空时跳过"憎恶处斩"与 shodan2</summary>
        public Person ByKunshu;
        /// <summary>攻方可动用的资金</summary>
        public int AvailableGold;
        /// <summary>攻方成员俸禄合计</summary>
        public int PaySum;
        /// <summary>取收押目的地当前已关押的俘虏数，随收押实时增长</summary>
        public System.Func<int> GetCaptiveCount;
        /// <summary>
        /// 攻方是否有关押俘虏的据点。
        /// 否则直接返回 false；据点陷落分支天然有据点，恒为 true。
        /// </summary>
        public bool HasDetainFacility = true;

        /// <summary>登用：返回是否成功（成功者已改属，后续不再处置）</summary>
        public System.Func<Person, bool> TryRecruit;
        /// <summary>收押：把俘虏关进目的地（城 or 部队）</summary>
        public System.Action<Person> Detain;
        /// <summary>释放：送回本国据点</summary>
        public System.Action<Person> Release;
        /// <summary>处斩：参数为（俘虏, 下令君主）</summary>
        public System.Action<Person, Person> Execute;
    }

    /// <summary>
    /// 俘虏裁决。
    ///
    /// com_judgement
    ///   shodan2
    ///   hobaku
    ///
    /// 【六道闸门顺序（严格照搬，不可调换）】
    /// <code>
    /// ① 君主憎恶此人 → 处斩
    /// ② 登用判定通过 → 加入我方
    /// ③ shodan2 掷中 → 处斩
    /// ④ 势力尚存的君主 → 释放
    /// ⑤ 能够关押 → 收押
    /// ⑥ 其余 → 释放
    /// </code>
    /// </summary>
    public static class HoryoShoguu
    {
        /// <summary>
        /// 与 <see cref="City.GoldCost"/> 的"每名俘虏 100 金/月"同一口径。
        /// </summary>
        public const int HoryoPay = 100;

        /// <summary>
        /// 批量裁决。
        /// 只读快照，不改动调用方的列表。
        /// </summary>
        /// <param name="prisoners">待裁决的俘虏</param>
        /// <param name="ctx">裁决上下文</param>
        public static void AiJudgeAll(List<Person> prisoners, HoryoShoguuContext ctx)
        {
            if (prisoners == null || ctx == null)
                return;

            // 快照：处置会改势力 / 名册 / 城市，不能边遍历边读源列表
            List<Person> persons = new List<Person>(prisoners);
            for (int i = 0; i < persons.Count; i++)
            {
                Person person = persons[i];
                if (person == null || person.IsDead)
                    continue;
                AiJudge(person, ctx);
            }
        }

        /// <summary>
        /// 单个俘虏的裁决（六道闸门，见类注释）。
        /// </summary>
        /// <param name="prisoner">待裁决的俘虏</param>
        /// <param name="ctx">裁决上下文</param>
        public static void AiJudge(Person prisoner, HoryoShoguuContext ctx)
        {
            if (prisoner == null || prisoner.IsDead || ctx == null)
                return;

            Person byKunshu = ctx.ByKunshu;

            // ① 憎恶 → 处斩
            if (byKunshu != null && byKunshu.IsHate(prisoner))
            {
                Sango.Log.Info($"*[俘虏]{byKunshu.Name} 厌恶 {prisoner.Name}，处斩");
                ctx.Execute?.Invoke(prisoner, byKunshu);
                return;
            }

            // ② 登用。成功即入伙，不再参与后续处置。
            if (ctx.TryRecruit != null && ctx.TryRecruit(prisoner))
            {
                Sango.Log.Info($"*[俘虏]{prisoner.Name} 加入了 {ctx.ByForce?.Name} 势力");
                return;
            }

            // ③ 处斩判定（必须在登用失败之后）。
            if (byKunshu != null && Shodan2(prisoner, byKunshu))
            {
                Sango.Log.Info($"*[俘虏]{byKunshu.Name} 决定处斩 {prisoner.Name}");
                ctx.Execute?.Invoke(prisoner, byKunshu);
                return;
            }

            // ④ 势力尚存的君主 → 释放。
            // （势力已灭的君主此时已下野，走 ⑤/⑥）。
            if (prisoner.IsActiveGovernor)
            {
                Sango.Log.Info($"*[俘虏]{prisoner.Name} 是一方之主，予以释放");
                ctx.Release?.Invoke(prisoner);
                return;
            }

            // ⑤ 收押。
            // hobaku() 第一句就是 `if (not self->remaining) return false;`
            // 目标势力已经没有任何据点时，俘虏留在手里没有意义
            // 这里用俘虏当前所属势力的城池数判定（势力已灭时 BelongForce 为空，自然为 false）。
            bool targetForceRemains = prisoner.BelongForce != null && prisoner.BelongForce.CityCount > 0;
            if (targetForceRemains && ctx.HasDetainFacility && CanAffordHobaku(ctx))
            {
                Sango.Log.Info($"*[俘虏]{prisoner.Name} 被 {ctx.ByForce?.Name} 收押");
                ctx.Detain?.Invoke(prisoner);
                return;
            }

            // ⑥ 释放
            Sango.Log.Info($"*[俘虏]{ctx.ByForce?.Name} 无力关押 {prisoner.Name}，予以释放");
            ctx.Release?.Invoke(prisoner);
        }

        /// <summary>
        /// 处斩判定。
        ///
        /// <code>
        /// 豁免：义兄弟 / 夫妻 / 君主亲爱此人 → 不斩
        /// 君主被俘
        ///   n = (君主野心 + 俘虏野心) * 2 - (max(最高能力,50) + max(平均能力,50)) / 2
        ///       + (16 - 君主义理) * 5 - 战死系数 - rand(20)
        /// 普通武将：
        ///   f = 100 - (max(最高能力,50) + max(平均能力,50)) / 2
        ///       - max(功绩,20000) / 2000 * (君主晋升意向==实绩 ? 1.5 : 1)
        ///       - 俘虏野心 * (君主晋升意向==义理 ? 5 : 1)
        ///       - rand(25) * (君主晋升意向==任意 ? 1.5 : 1)
        ///       - 战死系数
        /// return rand_bool(max(n, 0))
        /// </code>
        ///
        /// 两条处斩分支没有对应机制，未实现。
        /// </summary>
        /// <param name="prisoner">俘虏</param>
        /// <param name="kunshu">裁决方君主</param>
        /// <returns>处斩返回 true</returns>
        public static bool Shodan2(Person prisoner, Person kunshu)
        {
            if (prisoner == null || kunshu == null)
                return false;

            // 豁免三条：义兄弟 / 夫妻 / 亲爱
            if (CityStateSystem.IsSpouseOrSworn(prisoner, kunshu))
                return false;
            if (kunshu.IsLike(prisoner))
                return false;

            // 五项能力：最高值与平均值
            int maxStat = 0;
            int avgStat = 0;
            int[] stats = { prisoner.Command, prisoner.Strength, prisoner.Intelligence, prisoner.Politics, prisoner.Glamour };
            for (int i = 0; i < stats.Length; i++)
            {
                maxStat = System.Math.Max(maxStat, stats[i]);
                avgStat += stats[i];
            }
            avgStat /= stats.Length;

            // 战死系数
            int[] deathCoef = { 20, 10, 0 };
            int deathMode = (int)Sango.Core.Duel.DuelRules.GetBattleDeathMode();
            if (deathMode < 0) deathMode = 0;
            if (deathMode > 2) deathMode = 2;
            int death = deathCoef[deathMode];

            int n;
            if (prisoner.IsActiveGovernor)
            {
                n = (kunshu.ambition + prisoner.ambition) * 2;
                n -= (System.Math.Max(maxStat, 50) + System.Math.Max(avgStat, 50)) / 2;
                n += (16 - CityStateSystem.GetGiri(kunshu)) * 5;
                n -= death;
                n -= GameRandom.Range(0, 20);
            }
            else
            {
                int promotion = kunshu.promotion;
                float f = 0;
                f += 100 - (System.Math.Max(maxStat, 50) + System.Math.Max(avgStat, 50)) / 2;
                f -= System.Math.Max(prisoner.merit, 20000) / 2000 * (promotion == 1 ? 1.5f : 1f);
                f -= prisoner.ambition * (promotion == 3 ? 5 : 1);
                f -= GameRandom.Range(0, 25) * (promotion == 4 ? 1.5f : 1f);
                f -= death;
                n = (int)f;
            }

            return GameRandom.Chance(System.Math.Max(n, 0));
        }

        /// <summary>
        /// 赎金负担判定。
        ///
        /// <code>
        /// pay_sum = Σ(攻方成员俸禄) + (俘虏数 + 2) * horyo_pay_
        /// pay_sum *= 2
        /// 攻方资金 &lt; pay_sum → 关押不起，只能释放
        /// </code>
        ///
        /// 俘虏数每次都重新读取
        /// 所以连续收押会越来越贵。
        /// </summary>
        /// <param name="ctx">裁决上下文</param>
        /// <returns>关押得起返回 true</returns>
        public static bool CanAffordHobaku(HoryoShoguuContext ctx)
        {
            if (ctx == null)
                return false;

            int captiveCount = ctx.GetCaptiveCount != null ? ctx.GetCaptiveCount() : 0;
            int paySum = ctx.PaySum + (captiveCount + 2) * HoryoPay;
            paySum *= 2;
            return ctx.AvailableGold >= paySum;
        }

        /// <summary>
        /// 统计一批武将的俸禄合计。
        /// </summary>
        /// <param name="persons">武将列表</param>
        /// <returns>俸禄合计</returns>
        public static int SumPay(IList<Person> persons)
        {
            if (persons == null)
                return 0;
            int sum = 0;
            for (int i = 0; i < persons.Count; i++)
            {
                Person p = persons[i];
                if (p != null && p.Official != null)
                    sum += p.Official.cost;
            }
            return sum;
        }
    }
}
