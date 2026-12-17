namespace Sango.Core.Action
{
    /// <summary>
    /// 修改势力士气上限加成。
    /// <para>原版出处：熟练兵 TechId_Jukurenhei（s11_scen_obj_unit.cpp:380-386、
    /// s11_scen_obj_building.cpp:659-666）给部队与据点的气力上限 +20。</para>
    /// 本项目写入 Force.Bonus.MoraleLimit，由 City.CalculateMaxMorale 统一读取，
    /// 城内部队经 Troop.MaxMorale 派生获得，避免多条 Action 重复加值。
    /// 配置：{ "class": "ForceChangeMoraleLimit", "value": 20 }
    /// </summary>
    public class ForceChangeMoraleLimit : ForceChangeBonusBase
    {
        protected override void Apply(int sign)
        {
            ForceBonusData bonus = Bonus;
            if (bonus != null)
                bonus.AddMoraleLimit(value * sign);
        }
    }
}
