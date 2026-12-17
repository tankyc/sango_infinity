namespace Sango.Core.Action
{
    /// <summary>
    /// 修改势力带兵上限加成。
    /// <para>原版出处：军制改革 TechId_Gunseikaikaku（s11_sys_scen_person.cpp:1167-1168）
    /// 在 person_get_command 里给每个武将的指挥 +3000。</para>
    /// 本项目改为写入 Force.Bonus.TroopsLimit，由 Person.TroopsLimit 统一读取，
    /// 使守军指挥力等"读 Person.TroopsLimit"的场景也能拿到这份加成。
    /// 配置：{ "class": "ForceChangeTroopsLimit", "value": 3000 }
    /// </summary>
    public class ForceChangeTroopsLimit : ForceChangeBonusBase
    {
        protected override void Apply(int sign)
        {
            ForceBonusData bonus = Bonus;
            if (bonus != null)
                bonus.AddTroopsLimit(value * sign);
        }
    }
}
