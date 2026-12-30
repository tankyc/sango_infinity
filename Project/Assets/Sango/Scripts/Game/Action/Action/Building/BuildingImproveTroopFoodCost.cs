using Newtonsoft.Json.Linq;
using Sango.Core.Tools;
using System.Collections.Generic;

namespace Sango.Core.Action
{
    /// <summary>
    /// 提升范围内部队的粮食消耗
    /// value:提升值(百分比) bound: 生效范围 targetType: 作用目标范围, 0己方 1敌人 2所有
    /// 接入事件：无（容器触发）——由所在「触发器 + 效果」容器的触发器决定时机，单独挂载不生效
    /// </summary>
    public class BuildingImproveTroopFoodCost : BuildingImproveBase
    {
        /// <summary>
        /// 初始化
        /// </summary>
        /// <param name="p">JSON参数对象</param>
        /// <param name="sangoObjects">相关的游戏对象</param>
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            improveKey = "BuildingImproveTroopFoodCost";
            base.Init(p, sangoObjects);
        }

        protected override bool IsStronger(int current) =>
            value <= 0 && current <= 0 ? value < current : base.IsStronger(current);

        // 属性重算会重置特技倍率。直接取当前持有者，不在倍率上反复加减。
        internal static int Percent(Troop troop) =>
            troop.buildingImproveMap != null &&
            troop.buildingImproveMap.TryGetValue(nameof(BuildingImproveTroopFoodCost), out var effect) &&
            effect is BuildingImproveTroopFoodCost fort ? fort.value : 0;

    }
}
