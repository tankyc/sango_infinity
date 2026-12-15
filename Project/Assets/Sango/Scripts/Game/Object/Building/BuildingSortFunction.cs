using Sango.Core.Player;
using System.Collections.Generic;
using System.Text;

namespace Sango.Core
{
    public enum BuildingSortTileType : int
    {
        Name = 0,

    }

    public enum BuildingSortGroupType : int
    {
        //自定义,功能独有
        Custom = 0,
        //状态
        State,
        //战力
        FightPower,
        //兵装
        Item,
        //资金
        Gold,
        //兵粮
        Food,
        //灾害
        Disaster,

        Max
    }

    public class BuildingSortFunction : Singleton<BuildingSortFunction>
    {
        public delegate string BuildingValueStrGet(Building Building);
        public delegate int BuildingValueGet(Building Building);
        public delegate int BuildingSortFunc(Building Building1, Building Building2);

        /// <summary>
        /// 获取Building对象属性值的object类型代理
        /// </summary>
        /// <param name="building">建筑对象</param>
        /// <returns>属性值</returns>
        public delegate object BuildingValueObjGet(Building building);

        /// <summary>
        /// 设置Building对象属性值的代理
        /// </summary>
        /// <param name="building">建筑对象</param>
        /// <param name="value">新的属性值</param>
        public delegate void BuildingValueObjSet(Building building, object value);

        public Building CurBuilding;

        public class SortTitle : ObjectSortTitle
        {
            public BuildingValueStrGet valueStrGetCall;
            public BuildingSortFunc valueSortFunc;
            public BuildingValueObjGet valueObjGet;
            public BuildingValueObjSet valueObjSet;

            public override object GetValue(SangoObject obj)
            {
                return valueObjGet?.Invoke((Building)obj);
            }

            public override void SetValue(SangoObject obj, object value)
            {
                valueObjSet?.Invoke((Building)obj, value);
            }

            public override string GetValueStr(SangoObject obj)
            {
                return valueStrGetCall.Invoke((Building)obj);
            }

            public override int Sort(SangoObject a, SangoObject b)
            {
                return valueSortFunc.Invoke((Building)a, (Building)b);
            }

            public SortTitle Copy()
            {
                return new SortTitle
                {
                    name = name,
                    alignment = alignment,
                    width = width,
                    isNameColumn = isNameColumn,
                    nameExtraChars = nameExtraChars,
                    valueStrGetCall = valueStrGetCall,
                    valueSortFunc = valueSortFunc,
                    valueObjGet = valueObjGet,
                    valueObjSet = valueObjSet,
                    editType = editType,
                    dataSetType = dataSetType,
                    minValue = minValue,
                    maxValue = maxValue,
                    customData = customData,
                };
            }
        }

        /// <summary>
        /// 生成"建筑列表"各分类表卡（分页）的列定义。
        ///
        /// <para>
        /// 【第 0 列固定为建筑名】列表控件把第 0 列当作行名显示，所以每个分类都必须以 <see cref="SortByName"/> 开头。
        /// </para>
        /// <para>
        /// 【分类口径】
        /// 状态：势力/军团/所属城池/等级/状态/工人/耐久；
        /// 战力：射程、耐久、工人与归属（军事设施的战力体现为射程与耐久）；
        /// 兵装：产物、可产物列表、累积产出与工人；
        /// 资金：累积资金、资金产出、地格收获资金；
        /// 兵粮：累积兵粮、兵粮产出、地格收获兵粮；
        /// 灾害：状态、耐久、火场与归属。
        /// </para>
        /// <para>
        /// 【空值防护】BuildingType 是按 id 懒解析的可空引用（孤儿建筑可能为 null），
        /// 所有读取等级/射程/工人上限/产出配置的列都通过辅助方法做空值兜底。
        /// </para>
        /// </summary>
        /// <param name="BuildingSortTileGroupType">分类（表卡类型）</param>
        /// <param name="titleList">输出：该分类的列定义列表</param>
        public void GetSortTitleGroup(BuildingSortGroupType BuildingSortTileGroupType, List<ObjectSortTitle> titleList)
        {
            switch (BuildingSortTileGroupType)
            {
                case BuildingSortGroupType.State:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByBelongForce);
                        titleList.Add(SortByBelongCorps);
                        titleList.Add(SortByBelongBuilding);
                        titleList.Add(SortByLevel);
                        titleList.Add(SortByState);
                        titleList.Add(SortByWorkerCount);
                        titleList.Add(SortByDurability_DurabilityLimit);
                        break;
                    }
                case BuildingSortGroupType.FightPower:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByBelongForce);
                        titleList.Add(SortByBelongBuilding);
                        titleList.Add(SortByAttackRange);
                        titleList.Add(SortByDurability_DurabilityLimit);
                        titleList.Add(SortByWorkerCount);
                        break;
                    }
                case BuildingSortGroupType.Item:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByBelongBuilding);
                        titleList.Add(SortByProductItem);
                        titleList.Add(SortByProductItemList);
                        titleList.Add(SortByAccumulatedProduct);
                        titleList.Add(SortByWorkerCount);
                        break;
                    }
                case BuildingSortGroupType.Gold:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByBelongForce);
                        titleList.Add(SortByBelongBuilding);
                        titleList.Add(SortByAccumulatedGold);
                        titleList.Add(SortByGoldGain);
                        titleList.Add(SortByHarvestGold);
                        break;
                    }
                case BuildingSortGroupType.Food:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByBelongForce);
                        titleList.Add(SortByBelongBuilding);
                        titleList.Add(SortByAccumulatedFood);
                        titleList.Add(SortByFoodGain);
                        titleList.Add(SortByHarvestFood);
                        break;
                    }
                case BuildingSortGroupType.Disaster:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByBelongForce);
                        titleList.Add(SortByBelongBuilding);
                        titleList.Add(SortByState);
                        titleList.Add(SortByDurability_DurabilityLimit);
                        titleList.Add(SortByFireCount);
                        break;
                    }
            }
        }

        public string GetSortTitleGroupName(BuildingSortGroupType BuildingSortTileGroupType)
        {
            switch (BuildingSortTileGroupType)
            {
                case BuildingSortGroupType.State: return "状态";
                case BuildingSortGroupType.FightPower: return "战力";
                case BuildingSortGroupType.Item: return "兵装";
                case BuildingSortGroupType.Gold: return "资金";
                case BuildingSortGroupType.Food: return "兵粮";
                case BuildingSortGroupType.Disaster: return "灾害";
            }

            return "";
        }


        public static SortTitle SortByName = new SortTitle()
        {
            name = "建筑",
            width = 4.00f,
            // 设施类型缺失的孤儿建筑 Name 为 null（Building.Name = BuildingType?.Name），
            // 直接调用 CompareTo 会抛 NRE，导致建筑名表头排序整列失效；这里统一按空串兜底。
            valueStrGetCall = x => (x != null ? x.Name : null) ?? "—",
            valueSortFunc = (a, b) => string.Compare(a?.Name ?? string.Empty, b?.Name ?? string.Empty, System.StringComparison.Ordinal),
            valueObjGet = x => x.Name,
            valueObjSet = (x, v) => x.Name = (string)v,
            editType = DataEditType.Text,
        };

       
        public static SortTitle SortByBelongForce = new SortTitle()
        {
            isNameColumn = true,        // 名字列：显示势力名，宽度按剧本参数"名字最大支持字数"计算(1.05×字数)
            name = "势力",
            width = 2.40f,
            valueStrGetCall = x => x.BelongForce?.Name ?? "无",
            valueSortFunc = (a, b) => SangoObject.Compare(a.BelongForce, b.BelongForce),
            valueObjGet = x => x.BelongForce,
            valueObjSet = (x, v) => x.BelongForce = (Force)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.Force,
        };

        public static SortTitle SortByBelongCorps = new SortTitle()
        {
            name = "军团",
            width = 4.00f,
            valueStrGetCall = x => x.BelongCorps?.Name ?? "无",
            valueSortFunc = (a, b) => SangoObject.Compare(a.BelongCorps, b.BelongCorps),
            valueObjGet = x => x.BelongCorps,
            valueObjSet = (x, v) => x.BelongCorps = (Corps)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.Corps,
        };

        public static SortTitle SortByBelongBuilding = new SortTitle()
        {
            name = "所属",
            width = 2.40f,
            valueStrGetCall = x => x.BelongCity?.Name ?? "无",
            valueSortFunc = (a, b) => SangoObject.Compare(a.BelongCity, b.BelongCity),
            valueObjGet = x => x.BelongCity,
            valueObjSet = (x, v) => x.BelongCity = (City)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.City,
        };

        public static SortTitle SortByDurability = new SortTitle()
        {
            name = "耐久",
            width = 2.40f,
            valueStrGetCall = x => x.durability.ToString(),
            valueSortFunc = (a, b) => a.durability.CompareTo(b.durability),
            valueObjGet = x => x.durability,
            valueObjSet = (x, v) => x.durability = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        public static SortTitle SortByDurability_DurabilityLimit = new SortTitle()
        {
            name = "耐久",
            width = 2.40f,
            valueStrGetCall = x => $"{x.durability}/{x.DurabilityLimit}",
            valueSortFunc = (a, b) => a.durability.CompareTo(b.durability),
            valueObjGet = x => $"{x.durability}/{x.DurabilityLimit}",
            valueObjSet = null,
        };

        public static SortTitle GetSortByWorkSlot(int slotIndex)
        {
            return new SortTitle()
            {
                name = slotIndex == 0 ? "工作" : "",
                width = 2.00f,
                valueStrGetCall = x => x.GetWorker(slotIndex) != null ? x.GetWorker(slotIndex).Name : "-",
                // 【修正】旧实现比较的是 (a, a)，左右都是行 a 导致排序结果恒为 0；改为 a 与 b 比较
                valueSortFunc = (a, b) => SangoObject.Compare(a.GetWorker(slotIndex), b.GetWorker(slotIndex)),
                valueObjGet = x => x.GetWorker(slotIndex),
                valueObjSet = null,
            };
        }

        // ==================== 分类表卡新增展示列 ====================

        /// <summary>
        /// 建筑等级排序标题（读 BuildingType.level，类型缺失时显示"—"并按 0 参与排序）。
        /// </summary>
        public static SortTitle SortByLevel = new SortTitle()
        {
            name = "等级",
            width = 2.00f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => GetBuildingLevel(x) > 0 ? GetBuildingLevel(x).ToString() : "—",
            valueSortFunc = (a, b) => GetBuildingLevel(a).CompareTo(GetBuildingLevel(b)),
            valueObjGet = x => GetBuildingLevel(x),
            valueObjSet = null,
        };

        /// <summary>
        /// 建筑状态排序标题（损毁 / 建造中 / 升级中 / 工作中 / 空闲，只展示）。
        /// 判定顺序：耐久归零为损毁 → 未完成为建造中 → 升级中 → 工作中 → 空闲。
        /// </summary>
        public static SortTitle SortByState = new SortTitle()
        {
            name = "状态",
            width = 3.20f,
            alignment = (int)UnityEngine.TextAnchor.MiddleCenter,
            valueStrGetCall = x => GetBuildingStateText(x),
            valueSortFunc = (a, b) => GetBuildingStateOrder(a).CompareTo(GetBuildingStateOrder(b)),
            valueObjGet = x => GetBuildingStateOrder(x),
            valueObjSet = null,
        };

        /// <summary>
        /// 建筑工人数量排序标题（显示 工人数/工人上限，只展示；类型缺失时上限按 0 显示）。
        /// </summary>
        public static SortTitle SortByWorkerCount = new SortTitle()
        {
            name = "工人",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => $"{GetWorkerCount(x)}/{GetWorkerLimit(x)}",
            valueSortFunc = (a, b) => GetWorkerCount(a).CompareTo(GetWorkerCount(b)),
            valueObjGet = x => GetWorkerCount(x),
            valueObjSet = null,
        };

        /// <summary>
        /// 建筑射程排序标题（军事设施攻击范围，无攻击能力显示"—"，只展示）。
        /// 文本格式：最小=最大时显示单值，否则显示"最小~最大"；排序按最大射程。
        /// </summary>
        public static SortTitle SortByAttackRange = new SortTitle()
        {
            name = "射程",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleCenter,
            valueStrGetCall = x => GetAttackRangeText(x),
            valueSortFunc = (a, b) => GetAttackMaxRange(a).CompareTo(GetAttackMaxRange(b)),
            valueObjGet = x => GetAttackMaxRange(x),
            valueObjSet = null,
        };

        /// <summary>
        /// 建筑当前产物排序标题（读 Building.ProductItemId 翻译为道具名，未指定产物显示"—"，只展示）。
        /// </summary>
        public static SortTitle SortByProductItem = new SortTitle()
        {
            name = "产物",
            width = 3.20f,
            alignment = (int)UnityEngine.TextAnchor.MiddleLeft,
            valueStrGetCall = x => GetProductItemName(x),
            valueSortFunc = (a, b) => GetProductItemId(a).CompareTo(GetProductItemId(b)),
            valueObjGet = x => GetProductItemId(x),
            valueObjSet = null,
        };

        /// <summary>
        /// 建筑可产道具列表排序标题（读 BuildingType.productItems，多个以顿号分隔，只展示）。
        /// </summary>
        public static SortTitle SortByProductItemList = new SortTitle()
        {
            name = "可产物",
            width = 6.00f,
            alignment = (int)UnityEngine.TextAnchor.MiddleLeft,
            valueStrGetCall = x => GetProductItemListText(x),
            valueSortFunc = (a, b) => GetProductItemListCount(a).CompareTo(GetProductItemListCount(b)),
            valueObjGet = x => GetProductItemListCount(x),
            valueObjSet = null,
        };

        /// <summary>
        /// 建筑累积产出排序标题（读 Building.AccumulatedProduct，达到结算条件后清零入库，只展示）。
        /// </summary>
        public static SortTitle SortByAccumulatedProduct = new SortTitle()
        {
            name = "累积产出",
            width = 2.80f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => (x != null ? x.AccumulatedProduct : 0).ToString(),
            valueSortFunc = (a, b) => (a != null ? a.AccumulatedProduct : 0)
                .CompareTo(b != null ? b.AccumulatedProduct : 0),
            valueObjGet = x => x != null ? x.AccumulatedProduct : 0,
            valueObjSet = null,
        };

        /// <summary>
        /// 建筑累积资金排序标题（读 Building.AccumulatedGold，只展示）。
        /// </summary>
        public static SortTitle SortByAccumulatedGold = new SortTitle()
        {
            name = "累积资金",
            width = 2.80f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => (x != null ? x.AccumulatedGold : 0).ToString(),
            valueSortFunc = (a, b) => (a != null ? a.AccumulatedGold : 0)
                .CompareTo(b != null ? b.AccumulatedGold : 0),
            valueObjGet = x => x != null ? x.AccumulatedGold : 0,
            valueObjSet = null,
        };

        /// <summary>
        /// 建筑资金产出排序标题（读 BuildingType.goldGain，类型缺失按 0，只展示）。
        /// </summary>
        public static SortTitle SortByGoldGain = new SortTitle()
        {
            name = "资金产出",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => GetBuildingGoldGain(x).ToString(),
            valueSortFunc = (a, b) => GetBuildingGoldGain(a).CompareTo(GetBuildingGoldGain(b)),
            valueObjGet = x => GetBuildingGoldGain(x),
            valueObjSet = null,
        };

        /// <summary>
        /// 建筑地格收获资金排序标题（读 Building.cellHarvestTotalGold，只展示）。
        /// </summary>
        public static SortTitle SortByHarvestGold = new SortTitle()
        {
            name = "地格收获",
            width = 2.80f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => (x != null ? x.cellHarvestTotalGold : 0).ToString(),
            valueSortFunc = (a, b) => (a != null ? a.cellHarvestTotalGold : 0)
                .CompareTo(b != null ? b.cellHarvestTotalGold : 0),
            valueObjGet = x => x != null ? x.cellHarvestTotalGold : 0,
            valueObjSet = null,
        };

        /// <summary>
        /// 建筑累积兵粮排序标题（读 Building.AccumulatedFood，只展示）。
        /// </summary>
        public static SortTitle SortByAccumulatedFood = new SortTitle()
        {
            name = "累积兵粮",
            width = 2.80f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => (x != null ? x.AccumulatedFood : 0).ToString(),
            valueSortFunc = (a, b) => (a != null ? a.AccumulatedFood : 0)
                .CompareTo(b != null ? b.AccumulatedFood : 0),
            valueObjGet = x => x != null ? x.AccumulatedFood : 0,
            valueObjSet = null,
        };

        /// <summary>
        /// 建筑兵粮产出排序标题（读 BuildingType.foodGain，类型缺失按 0，只展示）。
        /// </summary>
        public static SortTitle SortByFoodGain = new SortTitle()
        {
            name = "兵粮产出",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => GetBuildingFoodGain(x).ToString(),
            valueSortFunc = (a, b) => GetBuildingFoodGain(a).CompareTo(GetBuildingFoodGain(b)),
            valueObjGet = x => GetBuildingFoodGain(x),
            valueObjSet = null,
        };

        /// <summary>
        /// 建筑地格收获兵粮排序标题（读 Building.cellHarvestTotalFood，只展示）。
        /// </summary>
        public static SortTitle SortByHarvestFood = new SortTitle()
        {
            name = "地格收获",
            width = 2.80f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => (x != null ? x.cellHarvestTotalFood : 0).ToString(),
            valueSortFunc = (a, b) => (a != null ? a.cellHarvestTotalFood : 0)
                .CompareTo(b != null ? b.cellHarvestTotalFood : 0),
            valueObjGet = x => x != null ? x.cellHarvestTotalFood : 0,
            valueObjSet = null,
        };

        /// <summary>
        /// 建筑火场排序标题（落在建筑占用格上的火焰数量，只展示）。
        /// 经 fire.cell.building 回溯建筑归属；熄灭的火焰（!IsAlive）不计。
        /// </summary>
        public static SortTitle SortByFireCount = new SortTitle()
        {
            name = "火场",
            width = 2.00f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => CountBuildingFires(x).ToString(),
            valueSortFunc = (a, b) => CountBuildingFires(a).CompareTo(CountBuildingFires(b)),
            valueObjGet = x => CountBuildingFires(x),
            valueObjSet = null,
        };

        // ==================== 分类表卡辅助方法 ====================

        /// <summary>读取建筑等级（BuildingType 缺失时返回 0）。</summary>
        static int GetBuildingLevel(Building building)
        {
            return building != null && building.BuildingType != null ? building.BuildingType.level : 0;
        }

        /// <summary>读取建筑工人上限（BuildingType 缺失时返回 0）。</summary>
        static int GetWorkerLimit(Building building)
        {
            return building != null && building.BuildingType != null ? building.BuildingType.workerLimit : 0;
        }

        /// <summary>读取建筑当前工人数（Workers 为空时返回 0）。</summary>
        static int GetWorkerCount(Building building)
        {
            if (building == null || building.Workers == null) return 0;
            return building.Workers.Count;
        }

        /// <summary>建筑状态文本（损毁 / 建造中 / 升级中 / 工作中 / 空闲）。</summary>
        static string GetBuildingStateText(Building building)
        {
            switch (GetBuildingStateOrder(building))
            {
                case 0: return "损毁";
                case 1: return "建造中";
                case 2: return "升级中";
                case 3: return "工作中";
                default: return "空闲";
            }
        }

        /// <summary>建筑状态排序权重：损毁0 / 建造中1 / 升级中2 / 工作中3 / 空闲4。</summary>
        static int GetBuildingStateOrder(Building building)
        {
            if (building == null) return 0;
            if (building.durability <= 0) return 0;
            if (!building.isComplate) return 1;
            if (building.isUpgrading) return 2;
            if (building.isWorking) return 3;
            return 4;
        }

        /// <summary>读取建筑最大攻击射程（无攻击或类型缺失时返回 0）。</summary>
        static int GetAttackMaxRange(Building building)
        {
            return building != null && building.BuildingType != null ? building.BuildingType.attackMaxRange : 0;
        }

        /// <summary>射程显示文本：无攻击显示"—"，最小=最大显示单值，否则"最小~最大"。</summary>
        static string GetAttackRangeText(Building building)
        {
            int max = GetAttackMaxRange(building);
            if (max <= 0) return "—";
            int min = building.BuildingType.attackMinRange;
            if (min < 1) min = 1;
            return min == max ? max.ToString() : $"{min}~{max}";
        }

        /// <summary>读取当前产物道具 Id（未指定返回 0）。</summary>
        static int GetProductItemId(Building building)
        {
            return building != null ? building.ProductItemId : 0;
        }

        /// <summary>把当前产物道具 Id 翻译成道具名（未指定显示"—"，查不到回退 Id 文本）。</summary>
        static string GetProductItemName(Building building)
        {
            int id = GetProductItemId(building);
            if (id <= 0) return "—";
            Scenario scenario = Scenario.Cur;
            ItemType itemType = scenario != null ? scenario.GetObject<ItemType>(id) : null;
            return itemType != null ? itemType.Name : id.ToString();
        }

        /// <summary>读取可产道具 Id 列表长度（类型或列表缺失返回 0）。</summary>
        static int GetProductItemListCount(Building building)
        {
            int[] ids = building != null && building.BuildingType != null ? building.BuildingType.productItems : null;
            return ids != null ? ids.Length : 0;
        }

        /// <summary>拼装可产道具名称文本（顿号分隔，没有可产道具显示"—"）。</summary>
        static string GetProductItemListText(Building building)
        {
            int[] ids = building != null && building.BuildingType != null ? building.BuildingType.productItems : null;
            if (ids == null || ids.Length == 0) return "—";

            Scenario scenario = Scenario.Cur;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < ids.Length; i++)
            {
                int id = ids[i];
                ItemType itemType = scenario != null ? scenario.GetObject<ItemType>(id) : null;
                string name = itemType != null ? itemType.Name : id.ToString();
                if (sb.Length > 0) sb.Append("、");
                sb.Append(name);
            }
            return sb.Length == 0 ? "—" : sb.ToString();
        }

        /// <summary>读取建筑的资金产出（BuildingType.goldGain，类型缺失返回 0）。</summary>
        static int GetBuildingGoldGain(Building building)
        {
            return building != null && building.BuildingType != null ? building.BuildingType.goldGain : 0;
        }

        /// <summary>读取建筑的兵粮产出（BuildingType.foodGain，类型缺失返回 0）。</summary>
        static int GetBuildingFoodGain(Building building)
        {
            return building != null && building.BuildingType != null ? building.BuildingType.foodGain : 0;
        }

        /// <summary>
        /// 统计落在该建筑占用格上的火焰数量（经 fire.cell.building 回溯建筑归属）。
        /// </summary>
        /// <param name="building">建筑对象</param>
        /// <returns>火场数量</returns>
        static int CountBuildingFires(Building building)
        {
            if (building == null) return 0;
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.fireSet == null) return 0;

            int count = 0;
            for (int i = 0; i < scenario.fireSet.Count; i++)
            {
                Fire fire = scenario.fireSet[i];
                if (fire == null || !fire.IsAlive) continue;
                Cell cell = fire.cell;
                if (cell != null && cell.building == building)
                    count++;
            }
            return count;
        }
    }
}
