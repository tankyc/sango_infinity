using System;
using System.Collections.Generic;
using Sango.Core;
using Sango.Tools.UndoRedo;

namespace Sango.Tools
{
    public partial class MapEditor
    {
        // 地图编辑不运行游戏开局事件。只绑定本剧本已有 ID，不通过 Scenario.Cur 查其他文档。
        internal static void BindCityReferences(Scenario source)
        {
            if (source?.citySet == null) return;
            var common = source.CommonData;
            if (source.corpsSet != null)
                foreach (Corps corps in source.corpsSet)
                {
                    if (corps == null || corps.Id <= 0) continue;
                    corps.BelongForce = corps.BelongForceId > 0 ? source.forceSet?.Get(corps.BelongForceId) : null;
                    corps.mComander = corps.Comander > 0 ? source.personSet?.Get(corps.Comander) : null;
                }
            if (source.forceSet != null)
                foreach (Force force in source.forceSet)
                {
                    if (force == null || force.Id <= 0) continue;
                    force.mGovernor = force.Governor > 0 ? source.personSet?.Get(force.Governor) : null;
                    // 头顶条通过 Force.Color 直接读 mFlag.color，精简剧本可能没有默认旗。
                    force.mFlag = common?.Flags?.Get(force.Flag) ?? common?.Flags?.Get(0)
                        ?? new Flag { Id = 0, color = UnityEngine.Color.white };
                }
            if (source.personSet != null)
                foreach (Person person in source.personSet)
                {
                    if (person == null || person.Id <= 0) continue;
                    person.BelongCity = person.BelongCityId > 0 ? source.citySet.Get(person.BelongCityId) : null;
                    person.CurrentCity = person.CurrentCityId > 0 ? source.citySet.Get(person.CurrentCityId) : null;
                    person.BelongCorps = person.BelongCorpsId > 0 ? source.corpsSet?.Get(person.BelongCorpsId) : null;
                }
            foreach (City city in source.citySet)
            {
                if (city == null || city.Id <= 0) continue;
                city.subCities.Clear();
                city.RebuildFeatures(source);
                city.BelongCorps = city.BelongCorpsId > 0 ? source.corpsSet?.Get(city.BelongCorpsId) : null;
                if (common?.BuildingTypes?.Get(city.BuildingTypeId) is BuildingType building)
                    city.BuildingType = building;
                if (common?.CityLevelTypes?.Get(city.CityLevelTypeId) is CityLevelType level)
                    city.CityLevelType = level;
                if (common?.Provinces?.Get(city.ProvinceId) is Province province)
                    city.province = province;
                if (city.NeighborList_list == null) continue;
                city.NeighborList.Clear();
                foreach (int id in city.NeighborList_list)
                {
                    City other = source.citySet.Get(id);
                    if (id > 0 && other != null && other != city && !city.NeighborList.Contains(other))
                        city.NeighborList.Add(other);
                }
            }
            foreach (City city in source.citySet)
            {
                if (city == null || city.Id <= 0) continue;
                City parent = city.BelongCityId > 0 ? source.citySet.Get(city.BelongCityId) : null;
                city.BelongCity = parent != city ? parent : null;
                city.BelongCity?.subCities.Add(city);
            }
        }

        internal static void SetParent(City child, City parent, int id)
        {
            child.BelongCity?.subCities.Remove(child);
            child.BelongCity = parent;
            child.BelongCityId = id;
            if (parent != null && !parent.subCities.Contains(child)) parent.subCities.Add(child);
        }

        // Export 直接序列化 NeighborList_list，编辑和回放时同步，避免依赖游戏存档钩子。
        internal static void SetNeighbor(City city, City other, int index)
        {
            var list = city.NeighborList.objects;
            list.Remove(other);
            if (index >= 0) list.Insert(Math.Min(index, list.Count), other);
            var ids = new int[list.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = list[i].Id;
            city.NeighborList_list = ids;
        }

        internal static City NearestParent(Scenario source, int x, int y, City exclude = null)
        {
            if (source?.citySet == null) return null;
            City nearest = null;
            long best = long.MaxValue;
            foreach (City candidate in source.citySet)
            {
                if (candidate == null || candidate.Id <= 0 || candidate == exclude || !candidate.IsCity()) continue;
                long dx = (long)candidate.x - x, dy = (long)candidate.y - y;
                long distance = dx * dx + dy * dy;
                if (distance < best) { nearest = candidate; best = distance; }
            }
            return nearest;
        }

        internal static bool CanPlaceCity(Scenario source, Render.MapGrid grid, int x, int y, City moving = null)
        {
            if (source?.citySet == null || grid?.GetGridData(x, y) == null) return false;
            foreach (City city in source.citySet)
                if (city != null && city.Id > 0 && city != moving && city.x == x && city.y == y) return false;
            return true;
        }

        // 删除后数据集可以复用 ID，仍有外部引用时必须保留原城，不能让引用意外指向下一座新城。
        internal static string CityDeletionBlocker(Scenario source, City city)
        {
            if (city == null || source?.citySet?.Get(city.Id) != city) return "请先选择城池";
            if (source.personSet != null)
                foreach (Person person in source.personSet)
                    if (person != null && (person.CurrentCityId == city.Id || person.BelongCityId == city.Id ||
                        person.CurrentCity == city || person.BelongCity == city || person.exchangePaymentCityId == city.Id))
                        return $"武将 {person.Id} 仍关联此城，请先调整剧本";
            if (source.buildingSet != null)
                foreach (Building building in source.buildingSet)
                    if (building != null && (building.BelongCityId == city.Id || building.BelongCity == city))
                        return $"建筑 {building.Id} 仍归属此城，请先调整剧本";
            if (source.corpsSet != null)
                foreach (Corps corps in source.corpsSet)
                    if (corps != null && (corps.districtTargetCityId == city.Id || corps.transportDestBuildingId == city.Id))
                        return $"军团 {corps.Id} 仍以此城为目标，请先调整剧本";
            if (source.troopsSet != null)
                foreach (Troop troop in source.troopsSet)
                    if (troop != null && (troop.deployTarget == city.Id ||
                        Troop.GetDeployTargetCityId(troop.missionType, troop.missionTarget) == city.Id))
                        return $"部队 {troop.Id} 仍以此城为目标，请先调整剧本";
            return null;
        }

        internal static Corps ResolveCityCorps(Scenario source, City city, int forceId)
        {
            if (forceId <= 0 || source?.corpsSet == null) return null;
            var current = city?.BelongCorps;
            if (current != null && current.BelongForceId == forceId) return current;
            var capital = source.forceSet?.Get(forceId)?.CapitalCorps;
            if (capital != null && capital.BelongForceId == forceId) return capital;
            foreach (Corps corps in source.corpsSet)
                if (corps != null && corps.BelongForceId == forceId) return corps;
            return null;
        }

        // City.BelongForce 是从军团派生的只读结果。归属和武将冗余 ID 必须一起回放。
        internal sealed class CityOwnerChange : IUndoableCommand
        {
            readonly City city;
            readonly Corps from, to;
            readonly int forceId, corpsId;
            readonly List<(Person person, Corps corps, int corpsId, int forceId)> residents =
                new List<(Person, Corps, int, int)>();

            internal CityOwnerChange(Scenario source, City city, Corps next)
            {
                this.city = city;
                from = city.BelongCorps;
                forceId = city.BelongForceId;
                corpsId = city.BelongCorpsId;
                to = next;
                if (source.personSet == null) return;
                foreach (Person person in source.personSet)
                    if (person != null && (person.BelongCityId == city.Id || person.BelongCity == city))
                        residents.Add((person, person.BelongCorps, person.BelongCorpsId, person.BelongForceId));
            }

            public string Description => "调整归属  " + city.Name;
            public void Execute() => Redo();
            public void Redo()
            {
                city.BelongCorps = to;
                city.BelongCorpsId = to?.Id ?? 0;
                city.BelongForceId = to?.BelongForceId ?? 0;
                foreach (var item in residents)
                {
                    item.person.BelongCorps = to;
                    item.person.BelongCorpsId = city.BelongCorpsId;
                    item.person.BelongForceId = city.BelongForceId;
                }
                (city.Render as EditorBuildingRender)?.UpdateInfo();
            }
            public void Undo()
            {
                city.BelongCorps = from;
                city.BelongCorpsId = corpsId;
                city.BelongForceId = forceId;
                foreach (var item in residents)
                {
                    item.person.BelongCorps = item.corps;
                    item.person.BelongCorpsId = item.corpsId;
                    item.person.BelongForceId = item.forceId;
                }
                (city.Render as EditorBuildingRender)?.UpdateInfo();
            }
            public void Destroy() => residents.Clear();
        }
    }
}
