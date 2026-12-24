namespace Sango.Core.Action
{
    /// <summary>
    /// 修改势力指定兵种的移动力加成。
    /// 按兵种给 movement +N
    /// 本项目写入 Force.Bonus.TroopMoveAbility，由 Troop.CalculateAttribute 统一读取。</para>
    /// 配置：{ "class": "ForceChangeTroopMoveAbility", "value": 6, "kinds": [2] }
    /// kinds 省略时作用于全兵种。
    /// <para>注意：特技版的 TroopAddMoveAbility 支持 checkLand（只判陆/只判水），
    /// 势力加成版本统一按兵种 kind 同时判断陆/水两型
    /// </summary>
    public class ForceChangeTroopMoveAbility : ForceChangeBonusBase
    {
        protected override void Apply(int sign)
        {
            ForceBonusData bonus = Bonus;
            if (bonus == null) return;

            int[] targets = TargetKinds;
            for (int i = 0; i < targets.Length; i++)
                bonus.AddTroopMoveAbility(targets[i], value * sign);
        }
    }
}
