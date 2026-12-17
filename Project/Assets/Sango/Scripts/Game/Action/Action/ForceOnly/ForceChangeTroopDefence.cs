namespace Sango.Core.Action
{
    /// <summary>
    /// 修改势力指定兵种的防御力加成。
    /// <para>原版出处：精锐枪/戟/弩/骑（s11_scen_obj_unit.cpp:1015-1047）按兵种
    /// 给 defense +10；本项目写入 Force.Bonus.TroopDefence，由 Troop.CalculateAttribute 统一读取。</para>
    /// 配置：{ "class": "ForceChangeTroopDefence", "value": 10, "kinds": [2] }
    /// kinds 省略时作用于全兵种。
    /// </summary>
    public class ForceChangeTroopDefence : ForceChangeBonusBase
    {
        protected override void Apply(int sign)
        {
            ForceBonusData bonus = Bonus;
            if (bonus == null) return;

            int[] targets = TargetKinds;
            for (int i = 0; i < targets.Length; i++)
                bonus.AddTroopDefence(targets[i], value * sign);
        }
    }
}
