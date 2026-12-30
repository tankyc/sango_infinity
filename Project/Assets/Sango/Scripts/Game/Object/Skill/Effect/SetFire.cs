using Newtonsoft.Json.Linq;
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
            if (targetCell == null || !HasWeightedValues(values, weight)) return;
            if (!GameRandom.Chance(probability, 10000))
                return;

            if (condition != null && !condition.Check(new SkillEffectConditionDatabase(this, targetCell)))
                return;

            int index = GameRandom.RandomWeightIndex(weight);
            int finalCount = values[index];

            Troop fireOwner = master?.master;
            Fire fire = Fire.IgniteDirect(Scenario.Cur, targetCell, fireOwner?.cell,
                fireOwner?.Intelligence ?? 0, finalCount, out bool fresh);

            // A completed fire trap owns its ignition sound at the burst.
            if (fire.Render?.IsEffectVisible() == true &&
                !(targetCell.building is Building facility && BuildingTrapEffect.IsFireTrap(facility)))
            {
                GameMedia.Instance.PlaySfx(86);
            }

            GameEvent.OnFireAdd?.Invoke(master, fire);

            // 特技光环：火焰伤害（百分比，按施法部队当前受到的光环加成结算）
            if (fireOwner != null)
            {
                int auraFire = AuraManager.GetValue(fireOwner, AuraActionBase.AURA_FIRE_DAMAGE);
                if (auraFire != 0)
                    fire.damage = Fire.ScaleDamage(fire.damage, 100L + auraFire);
            }

            fire.Action(master, fresh);
        }
    }
}
