using Sango.Core;
using UnityEngine;

namespace Sango.Render
{
    /// <summary>
    /// 把具体渲染器的创建方式注册给 Sango.Game 中的 RenderFactory。
    /// 放在 Sango.Render 程序集内，确保 Game 侧零编译引用。
    /// </summary>
    public static class RenderFactoryRegistration
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Register()
        {
            RenderFactory.TroopCreator = (troop, headbar) => new TroopRender(troop, headbar);
            RenderFactory.CityCreator = city => new CityRender(city);
            RenderFactory.BuildingCreator = building => new BuildingRender(building);
            RenderFactory.FireCreator = fire => new FireRender(fire);
            RenderFactory.GateCreator = gate => new GateRender(gate);
            RenderFactory.PortCreator = port => new PortRender(port);
            RenderFactory.EditorBuildingCreator = building => new Sango.Tools.EditorBuildingRender(building);
            RenderFactory.StrategyBuildingCreator = building => new StrategyBuildingRender(building);
        }
    }
}
