using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Sango.Mod;

namespace Sango.Core
{
    /// <summary>
    /// 单条地格覆盖配置（对应 <c>Data/MapFix/&lt;地图名&gt;.json</c> 数组中的一项）。
    ///
    /// 【按需配置】除坐标外所有字段都可空：只写需要修改的项，未写的字段保持地图原值。
    /// 例如只修正地域归属：<c>{ "x": 10, "y": 20, "area": 101 }</c>。
    /// </summary>
    public class MapCellFixItem
    {
        /// <summary>地格 X 坐标</summary>
        public int x;

        /// <summary>地格 Y 坐标</summary>
        public int y;

        /// <summary>所属城市 / 地域 Id（对应 <see cref="Cell.BelongCity"/>）；&lt;= 0 表示清空归属</summary>
        public int? area;

        /// <summary>地形类型 Id（对应 <see cref="TerrainType"/>）</summary>
        public int? terrain;

        /// <summary>地形状态位（对应 <see cref="Cell.terrainState"/>，内政 / 防守 / 贼等位掩码）</summary>
        public int? state;

        /// <summary><see cref="state"/> 的别名，便于数据里写成 terrainState</summary>
        [JsonProperty("terrainState")]
        public int? terrainState;

        /// <summary>是否可通行；不填则随地形自动判定</summary>
        public bool? moveAble;
    }

    public partial class Map
    {
        /// <summary>
        /// 本地图实例是否已应用过地格覆盖。
        /// <see cref="Load"/> 与 <see cref="Init"/> 两个入口都会尝试应用，用该标记避免重复加载同一份 JSON。
        /// </summary>
        bool cellFixApplied;

        /// <summary>
        /// 应用 <c>Data/MapFix/&lt;地图名&gt;.json</c> 的地格覆盖。
        ///
        /// 【加载方式】走 <see cref="ModManager.LoadFile"/>：基内容命中后由模组同名文件整文件覆盖，
        /// 与项目其它数据文件的模组覆盖口径一致。
        ///
        /// 【时机】在地图逻辑数据就绪之后、<see cref="Cell.Init"/> 计算格位之前应用，
        /// 这样改地形后水陆高度等信息也会按新地形重建。
        ///
        /// 【性能】只在存在同名文件时读盘一次、解析一次，再按配置条数线性套用；
        /// 无配置时不产生任何数组分配与遍历。
        /// </summary>
        /// <param name="scenario">当前剧本（用于解析地形与城市）</param>
        public void ApplyCellFix(Scenario scenario)
        {
            if (cellFixApplied || CellSet == null || scenario == null)
                return;
            cellFixApplied = true;

            string mapName = !string.IsNullOrEmpty(Name)
                ? Name
                : (scenario.Info != null ? scenario.Info.mapType : null);
            if (string.IsNullOrEmpty(mapName))
                return;

            string relativePath = $"Data/MapFix/{mapName}.json";
            ModManager.Instance.LoadFile(relativePath, file =>
            {
                List<MapCellFixItem> items;
                try
                {
                    items = JsonConvert.DeserializeObject<List<MapCellFixItem>>(File.ReadAllText(file));
                }
                catch (Exception e)
                {
                    Sango.Log.Error($"[地图修复] 解析 {relativePath} 失败：{e.Message}");
                    return;
                }

                if (items == null || items.Count == 0)
                    return;

                int applied = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    if (ApplyCellFixItem(items[i], scenario))
                        applied++;
                }

                Sango.Log.Info($"[地图修复] {relativePath} 已应用 {applied}/{items.Count} 条");
            });
        }

        /// <summary>
        /// 套用单条地格覆盖。只处理配置中出现的字段，未出现的保持原值。
        /// </summary>
        /// <param name="item">配置项</param>
        /// <param name="scenario">当前剧本</param>
        /// <returns>是否命中了有效地格</returns>
        bool ApplyCellFixItem(MapCellFixItem item, Scenario scenario)
        {
            if (item == null)
                return false;

            Cell cell = GetCell(item.x, item.y);
            if (cell == null)
                return false;

            // ① 地形：换类型时同步刷新通行性（未显式配置 moveAble 时以地形为准）
            if (item.terrain.HasValue)
            {
                TerrainType terrainType = scenario.CommonData != null
                    ? scenario.CommonData.TerrainTypes.Get(item.terrain.Value)
                    : null;
                if (terrainType != null)
                {
                    cell.TerrainType = terrainType;
                    cell.moveAble = terrainType.moveable;
                }
                else
                {
                    Sango.Log.Warning($"[地图修复] ({item.x},{item.y}) 地形 Id {item.terrain.Value} 不存在，跳过地形修改");
                }
            }

            // ② 通行性单独覆盖（在换地形之后生效）
            if (item.moveAble.HasValue)
                cell.moveAble = item.moveAble.Value;

            // ③ 地形状态位（state 优先，terrainState 为别名）
            int? state = item.state.HasValue ? item.state : item.terrainState;
            if (state.HasValue)
                cell.terrainState = state.Value;

            // ④ 地域归属：同步维护新旧城市的区域格列表，避免 AddAreaCell 重复累积
            if (item.area.HasValue)
            {
                City newCity = item.area.Value > 0 ? scenario.citySet.Get(item.area.Value) : null;
                if (item.area.Value > 0 && newCity == null)
                {
                    Sango.Log.Warning($"[地图修复] ({item.x},{item.y}) 地域 Id {item.area.Value} 不存在，跳过地域修改");
                }
                else if (cell.BelongCity != newCity)
                {
                    if (cell.BelongCity != null)
                        cell.BelongCity.areaCellList.Remove(cell);

                    cell.BelongCity = newCity;
                    if (newCity != null)
                        newCity.AddAreaCell(cell);
                }
            }

            return true;
        }
    }
}
