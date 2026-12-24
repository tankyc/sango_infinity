using System;
using System.IO;
using Sango.Core;
using Sango.Render;
using UnityEngine;

namespace Sango.Tools
{
    /// <summary>只供同步导出使用。复制会写入的字段和定位对象，武将等只读集合沿用原编号。</summary>
    internal static class MapScenarioScale
    {
        internal static Scenario Create(Scenario source, MapGrid grid, int scale)
        {
            if (source?.Info == null) throw new InvalidDataException("无法放大缺少信息的剧本");
            if (source.Info.isSave) throw new InvalidDataException("不能将游戏存档作为自建剧本导出");
            if (string.IsNullOrWhiteSpace(source.Info.name)) throw new InvalidDataException("请先填写剧本名称");
            if (grid == null) throw new InvalidDataException("缺少地图地格");
            var target = grid.ScaledBounds(scale);
            var result = (Scenario)source.CopyForMapExport();
            result.Info = source.Info.Clone();
            result.FilePath = null;
            result.citySet = CopySet(source.citySet, city =>
            {
                var obj = city.Render?.MapObject;
                if (obj)
                {
                    // 城池模型可能直接在场景中移动或旋转，读取姿态时不回写当前剧本。
                    var coord = grid.PositionToCoords(obj.position);
                    city.x = coord.x;
                    city.y = coord.y;
                    city.rot = obj.transform.rotation.eulerAngles.y * Mathf.Deg2Rad;
                }
                Place(city, "城池或关港");
            });
            result.buildingSet = CopySet(source.buildingSet, building => Place(building, "建筑"));
            result.troopsSet = CopySet(source.troopsSet, troop =>
            {
                troop.cellPos = Position(troop.cellPos, "部队", troop.Id);
                troop.missionTargetCellPos = Position(troop.missionTargetCellPos, "部队目标", troop.Id);
                // 只有「移动到地格」以这两个参数存 x、y。其他任务的参数与 missionTarget 均沿用原值。
                if (troop.missionType == (int)MissionType.TroopMovetoCell ||
                    troop.missionType == (int)MissionType.PlayerTroopMovetoCell)
                {
                    var dest = Position(new CellXY(troop.missionParams1, troop.missionParams2), "部队移动目标", troop.Id);
                    troop.missionParams1 = dest.x;
                    troop.missionParams2 = dest.y;
                }
            });
            result.fireSet = CopySet(source.fireSet, fire =>
            {
                fire.cellPos = Position(fire.cellPos, "火焰", fire.Id);
                fire.srcCellPos = Position(fire.srcCellPos, "火源", fire.Id);
            });
            if (source.fogExploredData?.Length > 0)
                result.fogExploredData = ExpandFog(source.fogExploredData, grid.bounds, target, scale);
            return result;

            void Place(BuildingBase building, string kind)
            {
                var cell = Position(new CellXY(building.x, building.y), kind, building.Id, false);
                building.x = cell.x;
                building.y = cell.y;
                building.Render = null;
            }

            CellXY Position(CellXY point, string kind, int id, bool optional = true)
            {
                if (optional && !point.IsValid) return point;
                if (!point.IsValid || point.x >= grid.bounds.x || point.y >= grid.bounds.y)
                    throw new InvalidDataException($"{kind} {id} 坐标 ({point.x}, {point.y}) 超出原地图");
                // 等价于 PositionToCoords(CoordsToPosition(x,y) * scale)。
                // odd-q 的奇数列下移半格，按整数半格运算避免边界处的浮点取整偏差。
                int x = checked((int)((2L * point.x + 1) * scale / 2));
                int y = checked((int)(((2L * point.y + (point.x & 1) + 1) * scale - (x & 1)) / 2));
                return new CellXY(x, Math.Min(y, target.y - 1));
            }
        }

        static SangoObjectSet<T> CopySet<T>(SangoObjectSet<T> source, Action<T> place) where T : SangoObject, new()
        {
            if (source == null) return null;
            var result = new SangoObjectSet<T>(Math.Max(2, source.Count + 1));
            source.ForEach(item =>
            {
                var copy = (T)item.CopyForMapExport();
                place(copy);
                result.Add(copy);
            });
            return result;
        }

        // FogState 的线性索引为 x * Height + y。按目标地格采样，避免分配两张 bool 图。
        static int[] ExpandFog(int[] source, Vector2Int size, Vector2Int target, int scale)
        {
            if (source.Length != checked((size.x * size.y + 31) / 32))
                throw new InvalidDataException("剧本的迷雾数据与原地图尺寸不符");
            var result = new int[checked((target.x * target.y + 31) / 32)];
            for (int x = 0; x < target.x; x++)
            {
                int start = Math.Min(x / scale, size.x - 1) * size.y;
                for (int y = 0; y < target.y; y++)
                {
                    int old = start + Math.Min(y / scale, size.y - 1);
                    if ((source[old >> 5] & (1 << (old & 31))) == 0) continue;
                    int index = x * target.y + y;
                    result[index >> 5] |= 1 << (index & 31);
                }
            }
            return result;
        }
    }
}
