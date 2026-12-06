using System;
using Sango.Render;

namespace Sango.Core
{
    /// <summary>
    /// 渲染器工厂：逻辑侧通过它创建渲染器，避免 Sango.Game 直接引用 Sango.Render 程序集。
    /// 具体创建委托由 Sango.Render 程序集在运行时注册。
    /// </summary>
    public static class RenderFactory
    {
        public static Func<Troop, bool, ITroopRender> TroopCreator;
        public static Func<City, IRender> CityCreator;
        public static Func<Building, IRender> BuildingCreator;
        public static Func<Fire, IRender> FireCreator;
        public static Func<Gate, IRender> GateCreator;
        public static Func<Port, IRender> PortCreator;
        public static Func<BuildingBase, IRender> EditorBuildingCreator;
        public static Func<StrategyBuilding, IRender> StrategyBuildingCreator;

        static bool reportedTroop;
        static bool reportedCity;
        static bool reportedBuilding;
        static bool reportedFire;
        static bool reportedGate;
        static bool reportedPort;
        static bool reportedEditorBuilding;
        static bool reportedStrategyBuilding;

        static void ReportMissing(string name, ref bool reported)
        {
            if (reported) return;
            reported = true;
            Sango.Log.Error($"[RenderFactory] 未注册 {name} 渲染器创建委托，Sango.Render 程序集可能未加载。");
        }

        public static ITroopRender CreateTroop(Troop troop) => CreateTroop(troop, true);

        public static ITroopRender CreateTroop(Troop troop, bool headbar)
        {
            if (TroopCreator == null) { ReportMissing("Troop", ref reportedTroop); return null; }
            return TroopCreator(troop, headbar);
        }

        public static IRender CreateCity(City city)
        {
            if (CityCreator == null) { ReportMissing("City", ref reportedCity); return null; }
            return CityCreator(city);
        }

        public static IRender CreateBuilding(Building building)
        {
            if (BuildingCreator == null) { ReportMissing("Building", ref reportedBuilding); return null; }
            return BuildingCreator(building);
        }

        public static IRender CreateFire(Fire fire)
        {
            if (FireCreator == null) { ReportMissing("Fire", ref reportedFire); return null; }
            return FireCreator(fire);
        }

        public static IRender CreateGate(Gate gate)
        {
            if (GateCreator == null) { ReportMissing("Gate", ref reportedGate); return null; }
            return GateCreator(gate);
        }

        public static IRender CreatePort(Port port)
        {
            if (PortCreator == null) { ReportMissing("Port", ref reportedPort); return null; }
            return PortCreator(port);
        }

        public static IRender CreateEditorBuilding(BuildingBase building)
        {
            if (EditorBuildingCreator == null) { ReportMissing("EditorBuilding", ref reportedEditorBuilding); return null; }
            return EditorBuildingCreator(building);
        }

        public static IRender CreateStrategyBuilding(StrategyBuilding building)
        {
            if (StrategyBuildingCreator == null) { ReportMissing("StrategyBuilding", ref reportedStrategyBuilding); return null; }
            return StrategyBuildingCreator(building);
        }
    }
}
