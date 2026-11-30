using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using Sango.Core.Action;

namespace Sango.Core
{
    /// <summary>
    /// 燃烧某个地方
    /// probability : 概率,万分比
    /// condition: 条件
    /// values : 回合数集合[]
    /// weight : 回合数命中的权重[]
    /// </summary>
    public class SetFire : SkillEffect
    {
        Condition condition;
        int probability;
        int [] values;
        int [] weight;

        public override void Init(JObject p, SkillInstance master)
        {
            base.Init(p, master);
            probability = p.Value<int>("probability");

            JArray array = p.Value<JArray>("values");
            List<int> list = new List<int>();
            for (int i = 0; i < array.Count; i++)
            {
                list.Add(array[i].Value<int>());
            }
            values = list.ToArray();

            array = p.Value<JArray>("weight");
            list.Clear();
            for (int i = 0; i < array.Count; i++)
            {
                list.Add(array[i].Value<int>());
            }

            weight = list.ToArray();

            JObject conObj = p.Value<JObject>("condition");
            if (conObj != null)
            {
                condition = Condition.Create(conObj.Value<string>("class"));
                condition.Init(conObj, master);
            }
        }

        public override void Action(Cell targetCell)
        {
            if (!GameRandom.Chance(probability, 10000))
                return;

            if (condition != null && !condition.Check(new SkillEffectConditionDatabase(this, targetCell)))
                return;

            int index = GameRandom.RandomWeightIndex(weight);
            int finalCount = values[index];

            Fire fire = targetCell.fire;
            if (fire == null)
            {
                fire = new Fire()
                {
                    damage = Scenario.Cur.Variables.baseFireDamage,
                    intelligence = master.master.Intelligence,
                    cell = targetCell,
                    // 来源格 = 施法部队所在格：火焰引燃火球 / 落石时用它算"触发方向"
                    srcCell = master.master != null ? master.master.cell : null,
                    generation = 0,                     // 技能直接点燃，视为第 0 代（满额蔓延概率）
                    counter = finalCount
                };
                Scenario.Cur.Add(fire);
                fire.Init(Scenario.Cur);
            }
            else
            {
                fire.intelligence = master.master.Intelligence;
                fire.counter = finalCount;
                // 【修正】对已有火焰再次施放火计，视为重新起火，代数归零，
                // 使其恢复满额蔓延概率，可与蔓延衰减区分开。
                fire.generation = 0;
            }

            if(fire.Render != null && fire.Render.IsVisible())
            {
                GameMedia.Instance.PlaySfx(86);
            }

            GameEvent.OnFireAdd?.Invoke(master, fire);

            // 特技光环：火焰伤害（百分比，按施法部队当前受到的光环加成结算）
            Troop fireOwner = master != null ? master.master : null;
            if (fireOwner != null)
            {
                int auraFire = AuraManager.GetValue(fireOwner, AuraActionBase.AURA_FIRE_DAMAGE);
                if (auraFire != 0)
                    fire.damage = fire.damage * (100 + auraFire) / 100;
            }

            targetCell.fire = fire;
            fire.Action();
        }
    }
}
