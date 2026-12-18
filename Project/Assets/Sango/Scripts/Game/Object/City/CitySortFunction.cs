using Sango.Core.Player;
using System.Collections.Generic;
using System.Text;

namespace Sango.Core
{
    public enum CitySortTileType : int
    {
        Name = 0,

    }

    public enum CitySortGroupType : int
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

    public class CitySortFunction : Singleton<CitySortFunction>
    {
        public delegate string CityValueStrGet(City city);
        public delegate int CityValueGet(City city);
        public delegate int CitySortFunc(City city1, City city2);

        /// <summary>
        /// 获取City对象属性值的object类型代理
        /// </summary>
        /// <param name="city">城市对象</param>
        /// <returns>属性值</returns>
        public delegate object CityValueObjGet(City city);

        /// <summary>
        /// 设置City对象属性值的代理
        /// </summary>
        /// <param name="city">城市对象</param>
        /// <param name="value">新的属性值</param>
        public delegate void CityValueObjSet(City city, object value);

        public City CurCity;

        public class SortTitle : ObjectSortTitle
        {
            public CityValueStrGet valueStrGetCall;
            public CitySortFunc valueSortFunc;
            public CityValueObjGet valueObjGet;
            public CityValueObjSet valueObjSet;

            public override object GetValue(SangoObject obj)
            {
                return valueObjGet?.Invoke((City)obj);
            }

            public override void SetValue(SangoObject obj, object value)
            {
                valueObjSet?.Invoke((City)obj, value);
            }

            public override string GetValueStr(SangoObject obj)
            {
                if (hideInFog && FogIntel.IsActive && !FogIntel.CanSeeCityDetail((City)obj))
                    return FogIntel.Unknown;
                return valueStrGetCall.Invoke((City)obj);
            }

            public override int Sort(SangoObject a, SangoObject b)
            {
                if (hideInFog && FogIntel.IsActive)
                {
                    bool visibleA = FogIntel.CanSeeCityDetail((City)a);
                    bool visibleB = FogIntel.CanSeeCityDetail((City)b);
                    if (!visibleA || !visibleB) return visibleA.CompareTo(visibleB);
                }
                return valueSortFunc.Invoke((City)a, (City)b);
            }

            public SortTitle Copy()
            {
                return new SortTitle
                {
                    hideInFog = hideInFog,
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
        /// 生成"城市列表"各分类表卡（分页）的列定义。
        ///
        /// <para>
        /// 【第 0 列固定为城池名】列表控件把第 0 列当作行名显示（见 UIObjectDisplay.UpdateSortContent
        /// 的 i==0 分支），所以每个分类都必须以 <see cref="SortByName"/> 开头，其余列才是该分类的展示数据。
        /// </para>
        /// <para>
        /// 【分类口径】
        /// 状态：归属/人员/设施/城防等基础概况；
        /// 战力：战力、兵力、伤兵、上限与气力（战力公式 = 1000 + 士兵，并受现役人数影响）；
        /// 兵装：按剧本道具类型逐库类开列库存，另附库存合计与仓库上限；
        /// 资金：现有资金、上限、收入、支出与结余，附带市价；
        /// 兵粮：现有兵粮、上限、收入、支出与结余，附带粮价；
        /// 灾害：当前/下月灾害、治安、耐久、粮价、火场与灾害减免。
        /// </para>
        /// <para>
        /// 【实时取值】列值均读取 City 的实时字段或计算接口（GoldCost/FoodCost/GetDisasterRateReduce 等），
        /// 不读回合缓存，与城池详情面板 UICityInformation / UICityInfoPanel 的展示口径保持一致。
        /// </para>
        /// </summary>
        /// <param name="citySortTileGroupType">分类（表卡类型）</param>
        /// <param name="titleList">输出：该分类的列定义列表</param>
        public void GetSortTitleGroup(CitySortGroupType citySortTileGroupType, List<ObjectSortTitle> titleList)
        {
            switch (citySortTileGroupType)
            {
                case CitySortGroupType.State:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByLeader);
                        titleList.Add(SortByBelongForce);
                        titleList.Add(SortByBelongCorps);
                        titleList.Add(SortByLevel);
                        titleList.Add(SortByAllPersonCountInfo);
                        titleList.Add(SortByWildCount);
                        titleList.Add(SortByCaptiveCount);
                        titleList.Add(SortByBuildingBuildCount_TotalCount);
                        titleList.Add(SortBySecurity_SecurityLimit);
                        titleList.Add(SortByDurability_DurabilityLimit);
                        titleList.Add(SortByMorale_MoraleLimit);
                        titleList.Add(SortByWarState);
                        break;
                    }
                case CitySortGroupType.FightPower:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByFightPower);
                        titleList.Add(SortByTroops);
                        titleList.Add(SortByWoundedTroops);
                        titleList.Add(SortByTroopsLimit);
                        titleList.Add(SortByMorale_MoraleLimit);
                        titleList.Add(SortByAllPersonCountInfo);
                        break;
                    }
                case CitySortGroupType.Item:
                    {
                        titleList.Add(SortByName);
                        // 兵装按剧本道具类型逐库类开列（与势力表卡 ForceSortFunction.CreateItemStoreColumns 同一套口径），
                        // 每列是该城 itemStore 中对应 storeKind 的库存数量；剧本数据缺失时只剩库存合计与仓库上限。
                        foreach (SortTitle itemTitle in CreateItemStoreColumns())
                            titleList.Add(itemTitle);
                        titleList.Add(SortByItemStroe);
                        titleList.Add(SortByStoreLimit);
                        break;
                    }
                case CitySortGroupType.Gold:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByGold);
                        titleList.Add(SortByGoldLimit);
                        titleList.Add(SortByTotalGainGold);
                        titleList.Add(SortByGoldCost);
                        titleList.Add(SortByGoldBalance);
                        titleList.Add(SortByHasBusiness);
                        break;
                    }
                case CitySortGroupType.Food:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByFood);
                        titleList.Add(SortByFoodLimit);
                        titleList.Add(SortByTotalGainFood);
                        titleList.Add(SortByFoodCost);
                        titleList.Add(SortByFoodBalance);
                        titleList.Add(SortByRate);
                        break;
                    }
                case CitySortGroupType.Disaster:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByDisaster);
                        titleList.Add(SortByNextDisaster);
                        titleList.Add(SortBySecurity_SecurityLimit);
                        titleList.Add(SortByDurability_DurabilityLimit);
                        titleList.Add(SortByRate);
                        titleList.Add(SortByFireCount);
                        titleList.Add(SortByDisasterRateReduce);
                        break;
                    }
            }
        }

        public string GetSortTitleGroupName(CitySortGroupType citySortTileGroupType)
        {
            switch (citySortTileGroupType)
            {
                case CitySortGroupType.State: return "状态";
                case CitySortGroupType.FightPower: return "战力";
                case CitySortGroupType.Item: return "兵装";
                case CitySortGroupType.Gold: return "资金";
                case CitySortGroupType.Food: return "兵粮";
                case CitySortGroupType.Disaster: return "灾害";
            }

            return "";
        }

        public static SortTitle SortById = new SortTitle()
        {
            name = "编号",
            width = 2.5f,
            valueStrGetCall = x => x.Id.ToString(),
            valueSortFunc = (a, b) => a.Id.CompareTo(b.Id),
            valueObjGet = x => x.Id,
            valueObjSet = (x, v) => x.Id = (int)v,
        };

        public static SortTitle SortByName = new SortTitle()
        {
            name = "城池",
            width = 4.00f,
            valueStrGetCall = x => x.Name,
            valueSortFunc = (a, b) => a.Name.CompareTo(b.Name),
            valueObjGet = x => x.Name,
            valueObjSet = (x, v) => x.Name = (string)v,
            editType = DataEditType.Text,
        };

        public static SortTitle SortByLeader = new SortTitle()
        {
            isNameColumn = true,        // 名字列：显示太守名，宽度按剧本参数"名字最大支持字数"计算(1.05×字数)
            hideInFog = true,
            name = "太守",
            width = 4.00f,
            valueStrGetCall = x => x.Leader?.Name ?? "---",
            valueSortFunc = (a, b) => SangoObject.Compare(a.Leader, b.Leader),
            valueObjGet = x => x.Leader,
            valueObjSet = (x, v) => x.Leader = (Person)v,
        };

        public static SortTitle SortByPersonCount = new SortTitle()
        {
            hideInFog = true,
            name = "现役",
            width = 2.40f,
            valueStrGetCall = x => x.allPersons.Count.ToString(),
            valueSortFunc = (a, b) => a.allPersons.Count.CompareTo(b.allPersons.Count),
            valueObjGet = x => x.allPersons.Count,
            valueObjSet = null,
        };

        /// <summary>
        /// 人口排序标题（显示并修改城池人口基础字段population）
        /// 人口上限受 PopulationLimit 限制：新人口系统开启时取城镇容量，
        /// 关闭时退化为"人口上限基础值 + 等级 × 每级增量"；此处仅编辑当前人口值
        /// </summary>
        public static SortTitle SortByPopulation = new SortTitle()
        {
            hideInFog = true,
            name = "人口",
            width = 4.00f,
            valueStrGetCall = x => x.population.ToString(),
            valueSortFunc = (a, b) => a.population.CompareTo(b.population),
            valueObjGet = x => x.population,
            valueObjSet = (x, v) => x.population = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        public static SortTitle SortByTroops = new SortTitle()
        {
            hideInFog = true,
            name = "士兵",
            width = 4.00f,
            valueStrGetCall = x => x.troops.ToString(),
            valueSortFunc = (a, b) => a.troops.CompareTo(b.troops),
            valueObjGet = x => x.troops,
            valueObjSet = (x, v) => x.troops = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        public static SortTitle SortByBaseTroopsLimit = new SortTitle()
        {
            hideInFog = true,
            name = "士兵上限",
            width = 4.00f,
            valueStrGetCall = x => x.troopsLimit.ToString(),
            valueSortFunc = (a, b) => a.troopsLimit.CompareTo(b.troopsLimit),
            valueObjGet = x => x.troopsLimit,
            valueObjSet = (x, v) => x.troopsLimit = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 10000,
        };

        public static SortTitle SortByTroopsLimit = new SortTitle()
        {
            hideInFog = true,
            name = "士兵上限",
            width = 4.00f,
            valueStrGetCall = x => x.TroopsLimit.ToString(),
            valueSortFunc = (a, b) => a.TroopsLimit.CompareTo(b.TroopsLimit),
            valueObjGet = x => x.TroopsLimit,
            valueObjSet = null,
        };

        public static SortTitle SortByGold = new SortTitle()
        {
            hideInFog = true,
            name = "资金",
            width = 4.00f,
            valueStrGetCall = x => x.gold.ToString(),
            valueSortFunc = (a, b) => a.gold.CompareTo(b.gold),
            valueObjGet = x => x.gold,
            valueObjSet = (x, v) => x.gold = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        public static SortTitle SortByGoldLimit = new SortTitle()
        {
            hideInFog = true,
            name = "资金上限",
            width = 4.00f,
            valueStrGetCall = x => x.GoldLimit.ToString(),
            valueSortFunc = (a, b) => a.GoldLimit.CompareTo(b.GoldLimit),
            valueObjGet = x => x.GoldLimit,
            valueObjSet = null,
        };

        /// <summary>
        /// 资金上限基础值排序标题（显示并修改金库大小的基础字段goldLimit）
        /// GoldLimit为只读计算属性(基础值+等级加成+额外加成)，无法直接写入，
        /// 需要修改基础值时使用本列，写入后持久化字段goldLimit同步生效
        /// </summary>
        public static SortTitle SortByBaseGoldLimit = new SortTitle()
        {
            hideInFog = true,
            name = "资金上限",
            width = 4.00f,
            valueStrGetCall = x => x.goldLimit.ToString(),
            valueSortFunc = (a, b) => a.goldLimit.CompareTo(b.goldLimit),
            valueObjGet = x => x.goldLimit,
            valueObjSet = (x, v) => x.goldLimit = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        public static SortTitle SortByFood = new SortTitle()
        {
            hideInFog = true,
            name = "兵粮",
            width = 4.00f,
            valueStrGetCall = x => x.food.ToString(),
            valueSortFunc = (a, b) => a.food.CompareTo(b.food),
            valueObjGet = x => x.food,
            valueObjSet = (x, v) => x.food = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        public static SortTitle SortByFoodLimit = new SortTitle()
        {
            hideInFog = true,
            name = "兵粮上限",
            width = 4.00f,
            valueStrGetCall = x => x.FoodLimit.ToString(),
            valueSortFunc = (a, b) => a.FoodLimit.CompareTo(b.FoodLimit),
            valueObjGet = x => x.FoodLimit,
            valueObjSet = null,
        };

        /// <summary>
        /// 兵粮上限基础值排序标题（显示并修改粮仓大小的基础字段foodLimit）
        /// FoodLimit为只读计算属性(基础值+等级加成+额外加成)，无法直接写入，
        /// 需要修改基础值时使用本列，写入后持久化字段foodLimit同步生效
        /// </summary>
        public static SortTitle SortByBaseFoodLimit = new SortTitle()
        {
            hideInFog = true,
            name = "兵粮上限",
            width = 4.00f,
            valueStrGetCall = x => x.foodLimit.ToString(),
            valueSortFunc = (a, b) => a.foodLimit.CompareTo(b.foodLimit),
            valueObjGet = x => x.foodLimit,
            valueObjSet = (x, v) => x.foodLimit = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        /// <summary>
        /// 仓库上限排序标题（显示城池仓库大小总值StoreLimit,只读）
        /// StoreLimit为只读计算属性(基础值+等级加成+额外加成),需要修改基础值时请使用SortByBaseStoreLimit
        /// </summary>
        public static SortTitle SortByStoreLimit = new SortTitle()
        {
            hideInFog = true,
            name = "仓库上限",
            width = 4.00f,
            valueStrGetCall = x => x.StoreLimit.ToString(),
            valueSortFunc = (a, b) => a.StoreLimit.CompareTo(b.StoreLimit),
            valueObjGet = x => x.StoreLimit,
            valueObjSet = null,
        };

        /// <summary>
        /// 仓库上限基础值排序标题（显示并修改仓库大小的基础字段storeLimit）
        /// StoreLimit为只读计算属性(基础值+等级加成+额外加成)，无法直接写入,
        /// 需要修改基础值时使用本列,写入后持久化字段storeLimit同步生效
        /// </summary>
        public static SortTitle SortByBaseStoreLimit = new SortTitle()
        {
            hideInFog = true,
            name = "仓库上限",
            width = 4.00f,
            valueStrGetCall = x => x.storeLimit.ToString(),
            valueSortFunc = (a, b) => a.storeLimit.CompareTo(b.storeLimit),
            valueObjGet = x => x.storeLimit,
            valueObjSet = (x, v) => x.storeLimit = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        public static SortTitle SortByLevel = new SortTitle()
        {
            name = "等级",
            width = 2.40f,
            valueStrGetCall = x => x.CityLevelType?.Name,
            valueSortFunc = (a, b) => a.CityLevelType.Id.CompareTo(b.CityLevelType.Id),
            valueObjGet = x => x.CityLevelType,
            valueObjSet = null,
        };

        public static SortTitle SortByIsFree = new SortTitle()
        {
            hideInFog = true,
            name = "空闲",
            width = 2.40f,
            valueStrGetCall = x => x.freePersons.Count.ToString(),
            valueSortFunc = (a, b) => a.freePersons.Count.CompareTo(b.freePersons.Count),
            valueObjGet = x => x.freePersons.Count,
            valueObjSet = null,
        };

        public static SortTitle SortByCaptiveCount = new SortTitle()
        {
            hideInFog = true,
            name = "俘虏",
            width = 2.40f,
            valueStrGetCall = x => x.captiveList.Count.ToString(),
            valueSortFunc = (a, b) => a.captiveList.Count.CompareTo(b.captiveList.Count),
            valueObjGet = x => x.captiveList.Count,
            valueObjSet = null,
        };

        public static SortTitle SortByWildCount = new SortTitle()
        {
            hideInFog = true,
            name = "在野",
            width = 2.40f,
            valueStrGetCall = x => x.wildPersons.Count.ToString(),
            valueSortFunc = (a, b) => a.wildPersons.Count.CompareTo(b.wildPersons.Count),
            valueObjGet = x => x.wildPersons.Count,
            valueObjSet = null,
        };

        public static SortTitle SortByBelongForce = new SortTitle()
        {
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
            hideInFog = true,
            name = "军团",
            width = 4.00f,
            valueStrGetCall = x => x.BelongCorps?.Name ?? "无",
            valueSortFunc = (a, b) => SangoObject.Compare(a.BelongCorps, b.BelongCorps),
            valueObjGet = x => x.BelongCorps,
            valueObjSet = (x, v) => x.BelongCorps = (Corps)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.Corps,
        };

        public static SortTitle SortByBelongCity = new SortTitle()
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

        /// <summary>
        /// 州排序标题（显示并修改城池所属州province）
        /// province为Province对象引用,通过下拉数据集DataSetType.Province选择
        /// </summary>
        public static SortTitle SortByProvince = new SortTitle()
        {
            name = "州",
            width = 2.40f,
            valueStrGetCall = x => x.province?.Name ?? "无",
            valueSortFunc = (a, b) => SangoObject.Compare(a.province, b.province),
            valueObjGet = x => x.province,
            valueObjSet = (x, v) => x.province = (Province)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.Province,
        };

        /// <summary>
        /// 邻接城市数量排序标题（显示并排序城池相邻城市数量）
        /// NeighborList为邻接城市列表,由地图道路连通关系决定,内容只读
        /// </summary>
        public static SortTitle SortByNeighborCount = new SortTitle()
        {
            name = "邻接",
            width = 2.40f,
            valueStrGetCall = x => x.NeighborList.Count.ToString(),
            valueSortFunc = (a, b) => a.NeighborList.Count.CompareTo(b.NeighborList.Count),
            valueObjGet = x => x.NeighborList.Count,
            valueObjSet = null,
        };

        /// <summary>
        /// 民心排序标题（显示并修改城池民心基础字段popularSupport）
        /// popularSupport为byte类型字段,民心范围0~100,参考地图编辑器FieldIntRanges设置
        /// </summary>
        public static SortTitle SortByPopularSupport = new SortTitle()
        {
            hideInFog = true,
            name = "民心",
            width = 2.40f,
            valueStrGetCall = x => x.popularSupport.ToString(),
            valueSortFunc = (a, b) => a.popularSupport.CompareTo(b.popularSupport),
            valueObjGet = x => x.popularSupport,
            valueObjSet = (x, v) => x.popularSupport = (byte)(int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
            maxValue = 100,
        };

        public static SortTitle SortBySecurity = new SortTitle()
        {
            hideInFog = true,
            name = "治安",
            width = 2.40f,
            valueStrGetCall = x => x.security.ToString(),
            valueSortFunc = (a, b) => a.security.CompareTo(b.security),
            valueObjGet = x => x.security,
            valueObjSet = (x, v) => x.security = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
            maxValue = 100,
        };

        public static SortTitle SortBySecurity_SecurityLimit = new SortTitle()
        {
            hideInFog = true,
            name = "治安",
            width = 2.40f,
            valueStrGetCall = x => $"{x.security}/100",
            valueSortFunc = (a, b) => a.security.CompareTo(b.security),
            valueObjGet = x => $"{x.security}/100",
            valueObjSet = null,
        };


        public static SortTitle SortByDurability = new SortTitle()
        {
            hideInFog = true,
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
            hideInFog = true,
            name = "耐久",
            width = 2.40f,
            valueStrGetCall = x => $"{x.durability}/{x.DurabilityLimit}",
            valueSortFunc = (a, b) => a.durability.CompareTo(b.durability),
            valueObjGet = x => $"{x.durability}/{x.DurabilityLimit}",
            valueObjSet = null,
        };

        /// <summary>
        /// 耐久上限基础值排序标题（显示并修改最大耐久的基础字段durabilityLimit）
        /// DurabilityLimit为只读计算属性(基础值+等级加成+额外加成)，无法直接写入，
        /// 需要修改上限基础值时使用本列，写入后持久化字段durabilityLimit同步生效
        /// </summary>
        public static SortTitle SortByBaseDurabilityLimit = new SortTitle()
        {
            hideInFog = true,
            name = "耐久上限",
            width = 4.00f,
            valueStrGetCall = x => x.durabilityLimit.ToString(),
            valueSortFunc = (a, b) => a.durabilityLimit.CompareTo(b.durabilityLimit),
            valueObjGet = x => x.durabilityLimit,
            valueObjSet = (x, v) => x.durabilityLimit = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        public static SortTitle SortByAllPersonCountInfo = new SortTitle()
        {
            hideInFog = true,
            name = "现役",
            width = 2.40f,
            valueStrGetCall = x => $"{x.freePersons.Count}/{x.allPersons.Count}",
            valueSortFunc = (a, b) => a.allPersons.Count.CompareTo(b.allPersons.Count),
            valueObjGet = x => $"{x.freePersons.Count}/{x.allPersons.Count}",
            valueObjSet = null,
        };

        public static SortTitle SortByBuildingBuildCount_TotalCount = new SortTitle()
        {
            hideInFog = true,
            name = "设施",
            width = 4.00f,
            valueStrGetCall = x => $"{x.GetInteriorCellUsedCount()}/{x.InteriorCellCount}",
            valueSortFunc = (a, b) => a.InteriorCellCount.CompareTo(b.InteriorCellCount),
            valueObjGet = x => $"{x.GetInteriorCellUsedCount()}/{x.InteriorCellCount}",
            valueObjSet = null,
        };

        public static SortTitle SortByMorale_MoraleLimit = new SortTitle()
        {
            hideInFog = true,
            name = "气力",
            width = 2.40f,
            valueStrGetCall = x => $"{x.morale}/{x.MaxMorale}",
            valueSortFunc = (a, b) => a.morale.CompareTo(b.morale),
            valueObjGet = x => $"{x.morale}/{x.MaxMorale}",
            valueObjSet = null,
        };

        public static SortTitle SortByMorale = new SortTitle()
        {
            hideInFog = true,
            name = "气力",
            width = 2.40f,
            valueStrGetCall = x => x.morale.ToString(),
            valueSortFunc = (a, b) => a.morale.CompareTo(b.morale),
            valueObjGet = x => x.morale,
            valueObjSet = (x, v) => x.morale = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
            maxValue = 100,
        };

        /// <summary>
        /// 城池库存合计排序标题（显示该城 itemStore 中所有库类兵装数量之和，只读）。
        /// <para>
        /// 【修正记录】旧实现误把 valueStrGetCall/valueSortFunc/valueObjGet/valueObjSet 都指向
        /// x.morale（气力），导致列名是"库存"却显示气力，编辑还会改掉气力；现改为读 itemStore.TotalNumber。
        /// </para>
        /// </summary>
        public static SortTitle SortByItemStroe = new SortTitle()
        {
            hideInFog = true,
            name = "库存",
            width = 3.20f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => GetItemTotal(x).ToString(),
            valueSortFunc = (a, b) => GetItemTotal(a).CompareTo(GetItemTotal(b)),
            valueObjGet = x => GetItemTotal(x),
            valueObjSet = null,
            editType = DataEditType.None,
        };

        public static SortTitle GetSortByItemId(int id)
        {
            ItemType itemType = Scenario.Cur.GetObject<ItemType>(id);
            return new SortTitle()
            {
                hideInFog = true,
                name = itemType.Name,
                width = 2.00f,
                valueStrGetCall = x => x.itemStore.GetNumber(itemType).ToString(),
                valueSortFunc = (a, b) => a.itemStore.GetNumber(itemType).CompareTo(b.itemStore.GetNumber(itemType)),
                valueObjGet = x => x.itemStore.GetNumber(itemType),
                valueObjSet = null,
            };
        }

        public static SortTitle GetSortByItemId(int id, City city)
        {
            ItemType itemType = Scenario.Cur.GetObject<ItemType>(id);
            if (itemType.kind == 3 || itemType.kind == 4)
            {
                ItemType tempType = Scenario.Cur.GetObject<ItemType>(id + 1);
                if (tempType.storeKind == itemType.storeKind && tempType.IsValid(city.BelongForce))
                {
                    itemType = tempType;
                }
            }
            return new SortTitle()
            {
                hideInFog = true,
                name = itemType.Name,
                width = 2.00f,
                valueStrGetCall = x => x.itemStore.GetNumber(itemType).ToString(),
                valueSortFunc = (a, b) => a.itemStore.GetNumber(itemType).CompareTo(b.itemStore.GetNumber(itemType)),
                valueObjGet = x => x.itemStore.GetNumber(itemType),
                valueObjSet = null,
            };
        }

        public static SortTitle SortByTotalGainGold = new SortTitle()
        {
            hideInFog = true,
            name = "资金收入",
            width = 2.40f,
            valueStrGetCall = x => x.totalGainGold.ToString(),
            valueSortFunc = (a, b) => a.totalGainGold.CompareTo(b.totalGainGold),
            valueObjGet = x => x.totalGainGold,
            valueObjSet = (x, v) => x.totalGainGold = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        public static SortTitle SortByTotalGainFood = new SortTitle()
        {
            hideInFog = true,
            name = "兵粮收入",
            width = 2.40f,
            valueStrGetCall = x => x.totalGainFood.ToString(),
            valueSortFunc = (a, b) => a.totalGainFood.CompareTo(b.totalGainFood),
            valueObjGet = x => x.totalGainFood,
            valueObjSet = (x, v) => x.totalGainFood = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        public static SortTitle SortByHasBusiness = new SortTitle()
        {
            hideInFog = true,
            name = "市价",
            width = 2.40f,
            valueStrGetCall = x => x.hasBusiness > 0 ? $"兵粮{x.hasBusiness}=资金1" : "无商人",
            valueSortFunc = (a, b) => a.hasBusiness.CompareTo(b.hasBusiness),
            valueObjGet = x => x.hasBusiness,
            valueObjSet = (x, v) => x.hasBusiness = (byte)(int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
            maxValue = 255,
        };

        // ==================== 分类表卡新增展示列 ====================

        /// <summary>
        /// 交战状态排序标题（领地内有敌方部队显示○，否则显示×）。
        /// 口径与城池信息窗口 UICityInformation 的 warLabel 一致：读 City.EnemyCount &gt; 0；
        /// 排序按敌方部队数量，交战中的城池自然排在前面。
        /// </summary>
        public static SortTitle SortByWarState = new SortTitle()
        {
            hideInFog = true,
            name = "交战",
            width = 2.00f,
            alignment = (int)UnityEngine.TextAnchor.MiddleCenter,
            valueStrGetCall = x => x != null && x.EnemyCount > 0 ? GameDefine.o : GameDefine.x,
            valueSortFunc = (a, b) => (a != null ? a.EnemyCount : 0).CompareTo(b != null ? b.EnemyCount : 0),
            valueObjGet = x => x != null ? x.EnemyCount : 0,
            valueObjSet = null,
        };

        /// <summary>
        /// 城池战力排序标题（读只读属性 City.FightPower，只展示不支持直接编辑）。
        /// 数值由 City.UpdateFightPower 在回合开始/AI 准备时刷新，公式为 1000 + 士兵，
        /// 再叠加现役人数上限制约；势力表卡的"国力"也沿用同一属性求和。
        /// </summary>
        public static SortTitle SortByFightPower = new SortTitle()
        {
            hideInFog = true,
            name = "战力",
            width = 3.20f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => (x != null ? x.FightPower : 0).ToString(),
            valueSortFunc = (a, b) => (a != null ? a.FightPower : 0).CompareTo(b != null ? b.FightPower : 0),
            valueObjGet = x => x != null ? x.FightPower : 0,
            valueObjSet = null,
        };

        /// <summary>
        /// 伤兵排序标题（读 City.woundedTroops，只展示）。
        /// 伤兵不参与战力公式，但会消耗粮食并在回合恢复时转为可用兵力，属于战力页的补充信息。
        /// </summary>
        public static SortTitle SortByWoundedTroops = new SortTitle()
        {
            hideInFog = true,
            name = "伤兵",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => (x != null ? x.woundedTroops : 0).ToString(),
            valueSortFunc = (a, b) => (a != null ? a.woundedTroops : 0).CompareTo(b != null ? b.woundedTroops : 0),
            valueObjGet = x => x != null ? x.woundedTroops : 0,
            valueObjSet = null,
        };

        /// <summary>
        /// 资金支出排序标题（在职武将俸禄 + 俘虏伙食，走 City.GoldCost，只展示）。
        /// 口径与城池信息面板的"资金支出"一致，供资金页直接对比收入与支出。
        /// </summary>
        public static SortTitle SortByGoldCost = new SortTitle()
        {
            hideInFog = true,
            name = "资金支出",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => GetGoldCost(x).ToString(),
            valueSortFunc = (a, b) => GetGoldCost(a).CompareTo(GetGoldCost(b)),
            valueObjGet = x => GetGoldCost(x),
            valueObjSet = null,
        };

        /// <summary>
        /// 资金结余排序标题（每回合资金收入 - 资金支出，只展示）。
        /// 负数表示每回合净亏损，方便在资金页一眼找出入不敷出的城。
        /// </summary>
        public static SortTitle SortByGoldBalance = new SortTitle()
        {
            hideInFog = true,
            name = "资金结余",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => GetGoldBalance(x).ToString(),
            valueSortFunc = (a, b) => GetGoldBalance(a).CompareTo(GetGoldBalance(b)),
            valueObjGet = x => GetGoldBalance(x),
            valueObjSet = null,
        };

        /// <summary>
        /// 兵粮支出排序标题（驻军与伤兵每月消耗的兵粮，走 City.FoodCost，只展示）。
        /// 口径与城池信息面板的"兵粮支出"一致。
        /// </summary>
        public static SortTitle SortByFoodCost = new SortTitle()
        {
            hideInFog = true,
            name = "兵粮支出",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => GetFoodCost(x).ToString(),
            valueSortFunc = (a, b) => GetFoodCost(a).CompareTo(GetFoodCost(b)),
            valueObjGet = x => GetFoodCost(x),
            valueObjSet = null,
        };

        /// <summary>
        /// 兵粮结余排序标题（每回合兵粮收入 - 兵粮支出，只展示）。
        /// 负数表示每回合净耗粮，粮仓见底后会触发逃兵。
        /// </summary>
        public static SortTitle SortByFoodBalance = new SortTitle()
        {
            hideInFog = true,
            name = "兵粮结余",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => GetFoodBalance(x).ToString(),
            valueSortFunc = (a, b) => GetFoodBalance(a).CompareTo(GetFoodBalance(b)),
            valueObjGet = x => GetFoodBalance(x),
            valueObjSet = null,
        };

        /// <summary>
        /// 粮价排序标题（显示 City.GetRateText，如"粮价 55（平稳）"，只展示）。
        /// 粮价由粮价系统逐月刷新，灾害会把它压到 30~40，丰收会抬到 60~70，
        /// 所以同时放进兵粮页与灾害页作为参考指标；排序按 rate 数值。
        /// </summary>
        public static SortTitle SortByRate = new SortTitle()
        {
            hideInFog = true,
            name = "粮价",
            width = 7.60f,
            alignment = (int)UnityEngine.TextAnchor.MiddleLeft,
            valueStrGetCall = x => x != null ? x.GetRateText() : "—",
            valueSortFunc = (a, b) => (a != null ? a.rate : 0).CompareTo(b != null ? b.rate : 0),
            valueObjGet = x => x != null ? x.rate : 0,
            valueObjSet = null,
        };

        /// <summary>
        /// 当前灾害排序标题（显示本城当前正在发生的灾害名，多个以顿号分隔，无灾害显示"无"，只展示）。
        /// 排序按当前灾害种类数量，方便把受灾城池排到前面。
        /// </summary>
        public static SortTitle SortByDisaster = new SortTitle()
        {
            hideInFog = true,
            name = "当前灾害",
            width = 4.50f,
            alignment = (int)UnityEngine.TextAnchor.MiddleLeft,
            valueStrGetCall = x => GetDisasterNames(x, false),
            valueSortFunc = (a, b) => CountDisasters(a, false).CompareTo(CountDisasters(b, false)),
            valueObjGet = x => CountDisasters(x, false),
            valueObjSet = null,
        };

        /// <summary>
        /// 下月灾害预报排序标题（显示本城下月将转正的灾害名，多个以顿号分隔，无预报显示"无"，只展示）。
        /// 数据源为 City.nextDisasterBits，供玩家提前防范或调整出兵。
        /// </summary>
        public static SortTitle SortByNextDisaster = new SortTitle()
        {
            hideInFog = true,
            name = "下月预报",
            width = 4.50f,
            alignment = (int)UnityEngine.TextAnchor.MiddleLeft,
            valueStrGetCall = x => GetDisasterNames(x, true),
            valueSortFunc = (a, b) => CountDisasters(a, true).CompareTo(CountDisasters(b, true)),
            valueObjGet = x => CountDisasters(x, true),
            valueObjSet = null,
        };

        /// <summary>
        /// 火场排序标题（统计该城领地格上正在燃烧的火焰数量，只展示）。
        /// 火焰是当前工程唯一的实体灾害对象（火计/特技点燃，熄灭时从 fireSet 摘除），
        /// 口径同 ForceSortFunction.CountFires：经 fire.cell.BelongCity 回溯城池归属。
        /// </summary>
        public static SortTitle SortByFireCount = new SortTitle()
        {
            hideInFog = true,
            name = "火场",
            width = 2.00f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => CountCityFires(x).ToString(),
            valueSortFunc = (a, b) => CountCityFires(a).CompareTo(CountCityFires(b)),
            valueObjGet = x => CountCityFires(x),
            valueObjSet = null,
        };

        /// <summary>
        /// 灾害减免排序标题（城内武将提供的灾害发生率降低百分比，显示为"X%"，只展示）。
        /// 取值走 City.GetDisasterRateReduce（取城内非俘虏武将 FeatureModifierType.DisasterImmune 的最大值），
        /// 与风水特技等机制叠加生效。
        /// </summary>
        public static SortTitle SortByDisasterRateReduce = new SortTitle()
        {
            hideInFog = true,
            name = "灾害减免",
            width = 3.20f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => (x != null ? x.GetDisasterRateReduce() : 0) + "%",
            valueSortFunc = (a, b) => (a != null ? a.GetDisasterRateReduce() : 0).CompareTo(b != null ? b.GetDisasterRateReduce() : 0),
            valueObjGet = x => x != null ? x.GetDisasterRateReduce() : 0,
            valueObjSet = null,
        };

        // ==================== 分类表卡辅助方法 ====================

        /// <summary>
        /// 汇总城池库存中所有库类的道具数量（读 ItemStore.TotalNumber，空库存返回 0）。
        /// </summary>
        /// <param name="city">城池对象</param>
        /// <returns>库存合计</returns>
        static int GetItemTotal(City city)
        {
            if (city == null || city.itemStore == null) return 0;
            return city.itemStore.TotalNumber;
        }

        /// <summary>
        /// 读取城池某个道具库类（ItemType.storeKind）的库存数量，空值统一返回 0。
        /// </summary>
        /// <param name="city">城池对象</param>
        /// <param name="storeKind">道具库类</param>
        /// <returns>库存数量</returns>
        static int GetItemCount(City city, int storeKind)
        {
            if (city == null || city.itemStore == null) return 0;
            return city.itemStore.GetNumber(storeKind);
        }

        /// <summary>
        /// 生成城市"兵装"表卡的逐库类列（一类一列）。
        /// <para>
        /// 列取自剧本 CommonData.ItemTypeList（已按 store 且 validTechId&lt;=0 过滤、按 Id 升序），
        /// 再按 storeKind 去重：同一 storeKind 的多个道具（如冲车/木兽同属一个库）共用一份库存，只开一列，
        /// 列名取最小 Id 的那个道具名。与 ForceSortFunction.CreateItemStoreColumns 同一套口径，
        /// 区别是这里直接读单城的 itemStore。
        /// </para>
        /// </summary>
        /// <returns>兵装列列表；剧本或道具数据缺失时返回空列表</returns>
        static List<SortTitle> CreateItemStoreColumns()
        {
            List<SortTitle> columns = new List<SortTitle>();
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.CommonData == null || scenario.CommonData.ItemTypeList == null)
                return columns;

            List<ItemType> itemTypes = scenario.CommonData.ItemTypeList;
            List<int> usedStoreKinds = new List<int>();
            for (int i = 0; i < itemTypes.Count; i++)
            {
                ItemType itemType = itemTypes[i];
                if (itemType == null) continue;
                // ItemTypeList 已按 Id 升序，第一个遇到某个 storeKind 的就是本列的列名代表
                if (usedStoreKinds.Contains(itemType.storeKind)) continue;
                usedStoreKinds.Add(itemType.storeKind);

                // 闭包要捕获每轮新建的局部副本，避免所有列读到循环变量的最后一个值
                int storeKind = itemType.storeKind;
                columns.Add(new SortTitle()
                {
                    hideInFog = true,
                    name = itemType.Name,
                    width = 2.60f,
                    alignment = (int)UnityEngine.TextAnchor.MiddleRight,
                    valueStrGetCall = x => GetItemCount(x, storeKind).ToString(),
                    valueSortFunc = (a, b) => GetItemCount(a, storeKind).CompareTo(GetItemCount(b, storeKind)),
                    valueObjGet = x => GetItemCount(x, storeKind),
                    valueObjSet = null,
                });
            }
            return columns;
        }

        /// <summary>
        /// 计算城池每月资金支出（走 City.GoldCost，城池为空返回 0）。
        /// </summary>
        /// <param name="city">城池对象</param>
        /// <returns>资金支出</returns>
        static int GetGoldCost(City city)
        {
            if (city == null) return 0;
            return city.GoldCost(Scenario.Cur);
        }

        /// <summary>
        /// 计算城池每回合资金结余（收入 - 支出）。
        /// </summary>
        /// <param name="city">城池对象</param>
        /// <returns>资金结余，负数为净亏损</returns>
        static int GetGoldBalance(City city)
        {
            if (city == null) return 0;
            return city.totalGainGold - GetGoldCost(city);
        }

        /// <summary>
        /// 计算城池每月兵粮支出（走 City.FoodCost；剧本为空时无法取消耗参数，返回 0 兜底）。
        /// </summary>
        /// <param name="city">城池对象</param>
        /// <returns>兵粮支出</returns>
        static int GetFoodCost(City city)
        {
            if (city == null) return 0;
            Scenario scenario = Scenario.Cur;
            if (scenario == null) return 0;
            return city.FoodCost(scenario);
        }

        /// <summary>
        /// 计算城池每回合兵粮结余（收入 - 支出）。
        /// </summary>
        /// <param name="city">城池对象</param>
        /// <returns>兵粮结余，负数为净耗粮</returns>
        static int GetFoodBalance(City city)
        {
            if (city == null) return 0;
            return city.totalGainFood - GetFoodCost(city);
        }

        /// <summary>
        /// 拼装城池当前或下月的灾害名称文本（多个以顿号分隔；无灾害显示"无"）。
        /// </summary>
        /// <param name="city">城池对象</param>
        /// <param name="next">true = 下月预报（nextDisasterBits）；false = 当前灾害（disasterBits）</param>
        /// <returns>灾害名称文本</returns>
        static string GetDisasterNames(City city, bool next)
        {
            if (city == null) return "无";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < (int)City.DisasterType.Max; i++)
            {
                City.DisasterType type = (City.DisasterType)i;
                if (!city.HasDisaster(type, next)) continue;
                if (sb.Length > 0) sb.Append("、");
                sb.Append(City.DisasterName(type));
            }
            return sb.Length == 0 ? "无" : sb.ToString();
        }

        /// <summary>
        /// 统计城池当前或下月的灾害种类数量（用于灾害列排序）。
        /// </summary>
        /// <param name="city">城池对象</param>
        /// <param name="next">true = 下月预报；false = 当前灾害</param>
        /// <returns>灾害种类数</returns>
        static int CountDisasters(City city, bool next)
        {
            if (city == null) return 0;
            int count = 0;
            for (int i = 0; i < (int)City.DisasterType.Max; i++)
            {
                if (city.HasDisaster((City.DisasterType)i, next))
                    count++;
            }
            return count;
        }

        /// <summary>
        /// 统计落在该城领地格上的火焰数量（一格一团火计一个；熄灭的火焰不计）。
        /// </summary>
        /// <param name="city">城池对象</param>
        /// <returns>火场数量</returns>
        static int CountCityFires(City city)
        {
            if (city == null) return 0;
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.fireSet == null) return 0;

            int count = 0;
            for (int i = 0; i < scenario.fireSet.Count; i++)
            {
                Fire fire = scenario.fireSet[i];
                if (fire == null || !fire.IsAlive) continue;
                Cell cell = fire.cell;
                if (cell != null && cell.BelongCity == city)
                    count++;
            }
            return count;
        }


        public static List<ObjectSortTitle> DefaultSortList = new List<ObjectSortTitle>
        {
            SortByName,
            SortByPersonCount,
            SortByBelongCity,
            SortByTroops,
            SortByGold,
            SortByFood,
            SortByLevel,

        };
    }
}
