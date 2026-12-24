namespace Sango.Core.Action
{
    /// <summary>
    /// 修改势力士气上限加成。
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
