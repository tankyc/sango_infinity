using System;
using Newtonsoft.Json.Linq;

namespace Sango.Core
{
    /// <summary>
    /// 治疗伤兵
    /// probability : 概率,万分比
    /// condition: 条件
    /// values : 值集合[] (百分比)
    /// weight : 值命中的权重[]
    /// </summary>
    public class RecureWoundedTroops : SkillEffect
    {
        Condition condition;
        int probability;
        int[] values;
        int[] weight;
        public override void Init(JObject p, SkillInstance master)
        {
            base.Init(p, master);

            probability = p.Value<int>("probability");

            values = p.Value<JArray>("values")?.ToObject<int[]>();
            weight = p.Value<JArray>("weight")?.ToObject<int[]>();

            JObject conObj = p.Value<JObject>("condition");
            if (conObj != null)
            {
                condition = Condition.Create(conObj.Value<string>("class"));
                condition.Init(conObj, master);
            }
        }

        public override void Action(Cell targetCell)
        {
            Troop target = targetCell?.troop;
            if (target == null || !target.IsAlive || !HasWeightedValues(values, weight)) return;

            if (!GameRandom.Chance(probability, 10000))
                return;

            if (condition != null && !condition.Check(new SkillEffectConditionDatabase(this, targetCell)))
                return;

            int index = GameRandom.RandomWeightIndex(weight);
            int finalCount = values[index];
            int before = target.troops;
            if (finalCount <= 0 || target.woundedTroops <= 0 || before >= target.MaxTroops) return;
            int requested = (int)Math.Min((long)target.woundedTroops * Math.Min(finalCount, 100) / 100,
                (long)target.MaxTroops - before);
            if (requested <= 0) return;

            target.ChangeTroops(requested, master, 0);
            // 编制已满或治疗被抵消时，不消耗未归队的伤兵。
            if (target.IsAlive && target.troops > before)
                target.woundedTroops = Math.Max(0, target.woundedTroops - (target.troops - before));
        }
    }
}
