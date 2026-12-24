namespace Sango.Core.Action
{
    /// <summary>
    /// 修改势力指定兵种的攻击力加成。
    /// <para>写入 Force.Bonus.TroopAttack，由 Troop.CalculateAttribute 统一读取。</para>
    /// 配置：{ "class": "ForceChangeTroopAttack", "value": 10, "kinds": [2] }
    /// kinds 省略时作用于全兵种。
    /// </summary>
    public class ForceChangeTroopAttack : ForceChangeBonusBase
    {
        protected override void Apply(int sign)
        {
            ForceBonusData bonus = Bonus;
            if (bonus == null) return;

            int[] targets = TargetKinds;
            for (int i = 0; i < targets.Length; i++)
                bonus.AddTroopAttack(targets[i], value * sign);
        }
    }
}
