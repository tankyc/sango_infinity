/*
 * 文件名：FogIntel.cs
 * 描述：战争迷雾统一情报可见性与脱敏判定服务
 */

using UnityEngine;

namespace Sango.Core
{
    /// <summary>
    /// 地图与对象对玩家侧的战争迷雾可见级别。
    /// </summary>
    public enum FogVisibility
    {
        /// <summary>第一层（羊皮纸）：未探索，完全不可知</summary>
        Unexplored = 0,

        /// <summary>第二层（黑雾）：已探索但当前无视野，仅保留静态地貌与城池外壳</summary>
        Explored = 1,

        /// <summary>当前视野内：实时可见</summary>
        Visible = 2,

        /// <summary>玩家势力或有效同盟：完全透明</summary>
        OwnOrAlly = 3,
    }

    /// <summary>
    /// 战争迷雾统一情报门禁与脱敏口径。
    /// 所有 UI 窗口、悬停浮窗、通用列表列定义、交互/委任/演出判定均应走本类，
    /// 确保全工程遵循同一套迷雾可见性规范。
    /// </summary>
    public static class FogIntel
    {
        /// <summary>迷雾脱敏占位符。</summary>
        public const string Unknown = "???";

        /// <summary>迷雾是否当前生效（剧本开启且世界就绪）。</summary>
        public static bool IsActive => FogSystem.Instance != null && FogSystem.Instance.IsActive;

        /// <summary>
        /// 编辑器豁免标记：打开剧本/城市/势力/人物编辑器时临时豁免脱敏，
        /// 防止编辑界面把真实数值显示成 ??? 或写回占位符。
        /// </summary>
        public static bool IsEditorBypass { get; set; }

        /// <summary>某势力是否属于玩家视野侧（玩家自身或有效同盟）。</summary>
        public static bool IsPlayerOrAlly(Force force)
        {
            if (force == null)
                return false;
            FogSystem fog = FogSystem.Instance;
            if (fog != null)
                return fog.IsPlayerSideCached(force);
            return force.IsPlayer;
        }

        /// <summary>查询指定逻辑格的可见级别。</summary>
        public static FogVisibility GetCellVisibility(int x, int y)
        {
            if (!IsActive || IsEditorBypass)
                return FogVisibility.OwnOrAlly;

            FogSystem fog = FogSystem.Instance;
            FogState state = fog != null ? fog.State : null;
            if (state == null)
                return FogVisibility.OwnOrAlly;

            if (state.IsVisible(x, y))
                return FogVisibility.Visible;
            if (state.IsExplored(x, y))
                return FogVisibility.Explored;
            return FogVisibility.Unexplored;
        }

        /// <summary>查询城池 / 关隘 / 港口的可见级别。</summary>
        public static FogVisibility GetCityVisibility(City city)
        {
            if (city == null)
                return FogVisibility.Unexplored;
            if (!IsActive || IsEditorBypass)
                return FogVisibility.OwnOrAlly;
            if (IsPlayerOrAlly(city.BelongForce))
                return FogVisibility.OwnOrAlly;
            return GetCellVisibility(city.x, city.y);
        }

        /// <summary>
        /// 查询建筑可见级别。
        /// 城/关/港在黑雾中返回 Explored，普通建筑在黑雾中返回 Unexplored（黑雾不显示敌方普通建筑）。
        /// </summary>
        public static FogVisibility GetBuildingVisibility(BuildingBase building)
        {
            if (building == null)
                return FogVisibility.Unexplored;
            if (building is City city)
                return GetCityVisibility(city);
            if (!IsActive || IsEditorBypass)
                return FogVisibility.OwnOrAlly;
            if (IsPlayerOrAlly(building.BelongForce))
                return FogVisibility.OwnOrAlly;

            FogVisibility cellVis = GetCellVisibility(building.x, building.y);
            return cellVis >= FogVisibility.Visible ? FogVisibility.Visible : FogVisibility.Unexplored;
        }

        /// <summary>查询部队的可见级别（部队仅在当前视野或友方侧可见）。</summary>
        public static FogVisibility GetTroopVisibility(Troop troop)
        {
            if (troop == null || !troop.IsAlive)
                return FogVisibility.Unexplored;
            if (!IsActive || IsEditorBypass)
                return FogVisibility.OwnOrAlly;
            if (IsPlayerOrAlly(troop.BelongForce))
                return FogVisibility.OwnOrAlly;

            Cell c = troop.cell;
            if (c == null)
                return FogVisibility.Unexplored;

            return GetCellVisibility(c.x, c.y) >= FogVisibility.Visible
                ? FogVisibility.Visible
                : FogVisibility.Unexplored;
        }

        /// <summary>玩家是否已发现该势力。</summary>
        public static bool IsForceKnown(Force force)
        {
            if (force == null)
                return false;
            if (!IsActive || IsEditorBypass)
                return true;
            if (IsPlayerOrAlly(force))
                return true;
            FogSystem fog = FogSystem.Instance;
            return fog == null || fog.IsForceKnown(force);
        }

        /// <summary>是否可查看城池实时军政详情（兵力/耐久/金粮/兵装/武将）。</summary>
        public static bool CanSeeCityDetail(City city)
        {
            if (city == null)
                return false;
            return !IsActive || IsEditorBypass || GetCityVisibility(city) >= FogVisibility.Visible;
        }

        /// <summary>是否可查看势力完整汇总详情（仅玩家与同盟）。</summary>
        public static bool CanSeeForceDetail(Force force)
        {
            if (force == null)
                return false;
            return !IsActive || IsEditorBypass || IsPlayerOrAlly(force);
        }

        /// <summary>地图/交互中是否可见该建筑（城池已探索即可见壳，普通建筑需当前视野）。</summary>
        public static bool CanSeeBuilding(BuildingBase building)
        {
            if (building == null)
                return false;
            if (!IsActive || IsEditorBypass)
                return true;
            if (building is City city)
                return GetCityVisibility(city) >= FogVisibility.Explored;
            return GetBuildingVisibility(building) >= FogVisibility.Visible;
        }

        /// <summary>地图/列表/交互中是否可见该部队。</summary>
        public static bool CanSeeTroop(Troop troop)
        {
            if (troop == null || !troop.IsAlive)
                return false;
            return !IsActive || IsEditorBypass || GetTroopVisibility(troop) >= FogVisibility.Visible;
        }

        /// <summary>是否可查看武将的实时动向（所在城、当前位置、任务、行动状态、忠诚等）。</summary>
        public static bool CanSeePersonRealtime(Person person)
        {
            if (person == null)
                return false;
            if (!IsActive || IsEditorBypass)
                return true;
            if (IsPlayerOrAlly(person.BelongForce))
                return true;
            if (person.mBelongTroop != null)
                return CanSeeTroop(person.mBelongTroop);
            if (person.CurrentCity != null)
                return CanSeeCityDetail(person.CurrentCity);
            return false;
        }

        /// <summary>世界坐标所在格当前是否在玩家视野内。</summary>
        public static bool IsWorldPosVisible(Vector3 worldPos)
        {
            if (!IsActive || IsEditorBypass)
                return true;
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.Map == null)
                return true;
            Cell cell = scenario.Map.GetCell(worldPos);
            if (cell == null)
                return false;
            FogSystem fog = FogSystem.Instance;
            return fog == null || fog.State == null || fog.State.IsVisible(cell.x, cell.y);
        }
    }
}
