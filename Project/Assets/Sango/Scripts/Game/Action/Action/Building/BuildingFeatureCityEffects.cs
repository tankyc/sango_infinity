using Newtonsoft.Json.Linq;
using Sango.Core.Tools;

namespace Sango.Core.Action
{
    /// <summary>
    /// 建筑特色（作用于所属城池）基类。
    ///
    /// 与 <see cref="ForceBuildingActionBase"/> 的区别：
    ///   · 宿主是 <see cref="BuildingBase"/>：既可以是普通建筑，也可以是城 / 关 / 港；
    ///   · 城 / 关 / 港宿主直接取自身；建筑宿主取 <c>Building.BelongCity</c>，且要求建筑已完工、存活；
    ///   · 参数统一读 <c>value</c>，具体含义由子类决定。
    /// </summary>
    public abstract class BuildingFeatureCityActionBase : BuildingActionBase
    {
        /// <summary>配置数值（含义由子类决定）</summary>
        protected int value;

        /// <summary>宿主建筑（宿主是城 / 关 / 港时为 null）</summary>
        protected Building HostBuilding => Building as Building;

        /// <summary>特色最终作用的城池：宿主自己是据点时用自己，否则用宿主建筑所属城</summary>
        protected City HostCity => GetHostCity(Building);

        /// <summary>取任意 BuildingBase 对应的城池；城 / 关 / 港直接返回自身</summary>
        protected static City GetHostCity(BuildingBase building)
        {
            if (building == null)
                return null;
            return building as City ?? building.BelongCity;
        }

        /// <summary>宿主是否有效：据点宿主始终有效；建筑宿主要求已完工并存活</summary>
        protected bool IsHostReady()
        {
            if (Building == null || !Building.IsAlive)
                return false;
            if (Building is City)
                return true;

            Building host = HostBuilding;
            return host != null && host.isComplate && host.BelongCity != null;
        }

        /// <summary>目标城池是否就是特色最终作用的城</summary>
        protected bool IsHostCity(City city)
        {
            return city != null && IsHostReady() && HostCity == city;
        }

        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            value = p != null ? p.Value<int>("value") : 0;
        }

        public override void Execute(Trigger trigger)
        {
        }
    }

    /// <summary>
    /// 建筑特色：提高所属城池的资金收入（value 为百分比，100 = 不变）。
    /// 接入事件：OnCityCalculateGoldHarvest。
    /// </summary>
    public class BuildingFeatureCityGoldHarvest : BuildingFeatureCityActionBase
    {
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            if (Building == null)
                return;
            GameEvent.OnCityCalculateGoldHarvest += OnCityCalculateGoldHarvest;
        }

        public override void Clear()
        {
            GameEvent.OnCityCalculateGoldHarvest -= OnCityCalculateGoldHarvest;
        }

        void OnCityCalculateGoldHarvest(City city, OverrideData<int> data)
        {
            if (!IsHostCity(city) || data == null)
                return;
            data.Value = data.Value * (100 + value) / 100;
        }
    }

    /// <summary>
    /// 建筑特色：提高所属城池的粮食收入（value 为百分比，100 = 不变）。
    /// 接入事件：OnCityCalculateFoodHarvest。
    /// </summary>
    public class BuildingFeatureCityFoodHarvest : BuildingFeatureCityActionBase
    {
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            if (Building == null)
                return;
            GameEvent.OnCityCalculateFoodHarvest += OnCityCalculateFoodHarvest;
        }

        public override void Clear()
        {
            GameEvent.OnCityCalculateFoodHarvest -= OnCityCalculateFoodHarvest;
        }

        void OnCityCalculateFoodHarvest(City city, OverrideData<int> data)
        {
            if (!IsHostCity(city) || data == null)
                return;
            data.Value = data.Value * (100 + value) / 100;
        }
    }

    /// <summary>
    /// 建筑特色：降低所属城池的粮食消耗（value 为减免百分比，0~100）。
    /// 接入事件：OnCityCalculateFoodCost。
    /// </summary>
    public class BuildingFeatureCityFoodCost : BuildingFeatureCityActionBase
    {
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            if (Building == null || value <= 0)
                return;
            GameEvent.OnCityCalculateFoodCost += OnCityCalculateFoodCost;
        }

        public override void Clear()
        {
            GameEvent.OnCityCalculateFoodCost -= OnCityCalculateFoodCost;
        }

        void OnCityCalculateFoodCost(City city, Scenario scenario, OverrideData<int> data)
        {
            if (!IsHostCity(city) || data == null)
                return;
            int percent = value > 100 ? 100 : value;
            data.Value = data.Value * (100 - percent) / 100;
        }
    }

    /// <summary>
    /// 建筑特色：提高所属城池的内政工作速度（value 为百分比，100 = 不变）。
    /// 接入事件：OnCityCalculateWorkSpeed。
    /// </summary>
    public class BuildingFeatureCityWorkSpeed : BuildingFeatureCityActionBase
    {
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            if (Building == null)
                return;
            GameEvent.OnCityCalculateWorkSpeed += OnCityCalculateWorkSpeed;
        }

        public override void Clear()
        {
            GameEvent.OnCityCalculateWorkSpeed -= OnCityCalculateWorkSpeed;
        }

        void OnCityCalculateWorkSpeed(CityWorkContext context)
        {
            if (context == null || !IsHostCity(context.city))
                return;
            context.speedFactor = context.speedFactor * (100 + value) / 100;
        }
    }

    /// <summary>
    /// 建筑特色：提高所属城池的耐久上限（value 为绝对值）。
    /// 接入事件：OnCityCalculateMaxDurability。
    /// </summary>
    public class BuildingFeatureCityDurabilityLimit : BuildingFeatureCityActionBase
    {
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            if (Building == null || value == 0)
                return;
            GameEvent.OnCityCalculateMaxDurability += OnCityCalculateMaxDurability;
        }

        public override void Clear()
        {
            GameEvent.OnCityCalculateMaxDurability -= OnCityCalculateMaxDurability;
        }

        void OnCityCalculateMaxDurability(City city, OverrideData<int> data)
        {
            if (!IsHostCity(city) || data == null)
                return;
            data.Value += value;
        }
    }

    /// <summary>
    /// 建筑特色：提高所属城池每回合的耐久自然回复量（value 为百分比，100 = 不变）。
    /// 接入事件：OnCityCalculateDurabilityRecover。
    /// </summary>
    public class BuildingFeatureCityDurabilityRecover : BuildingFeatureCityActionBase
    {
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            if (Building == null)
                return;
            GameEvent.OnCityCalculateDurabilityRecover += OnCityCalculateDurabilityRecover;
        }

        public override void Clear()
        {
            GameEvent.OnCityCalculateDurabilityRecover -= OnCityCalculateDurabilityRecover;
        }

        void OnCityCalculateDurabilityRecover(City city, OverrideData<int> data)
        {
            if (!IsHostCity(city) || data == null)
                return;
            data.Value = data.Value * (100 + value) / 100;
        }
    }

    /// <summary>
    /// 建筑特色：降低所属城池受到的耐久伤害（value 为减免百分比，0~100）。
    /// 接入事件：OnBuildingCheckDurabilityDamage。
    /// </summary>
    public class BuildingFeatureCityDurabilityReduce : BuildingFeatureCityActionBase
    {
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            if (Building == null || value <= 0)
                return;
            GameEvent.OnBuildingCheckDurabilityDamage += OnBuildingCheckDurabilityDamage;
        }

        public override void Clear()
        {
            GameEvent.OnBuildingCheckDurabilityDamage -= OnBuildingCheckDurabilityDamage;
        }

        void OnBuildingCheckDurabilityDamage(BuildingBase building, SangoObject atk, OverrideData<int> data)
        {
            if (data == null || data.Value >= 0)
                return;
            City city = building as City;
            if (city == null || !IsHostCity(city))
                return;

            int percent = value > 100 ? 100 : value;
            data.Value = data.Value * (100 - percent) / 100;
        }
    }

    /// <summary>
    /// 建筑特色：提高所属城池的驻军兵力上限（value 为绝对值）。
    /// 接入事件：OnCityCalculateMaxTroops。
    /// </summary>
    public class BuildingFeatureCityTroopsLimit : BuildingFeatureCityActionBase
    {
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            if (Building == null || value == 0)
                return;
            GameEvent.OnCityCalculateMaxTroops += OnCityCalculateMaxTroops;
        }

        public override void Clear()
        {
            GameEvent.OnCityCalculateMaxTroops -= OnCityCalculateMaxTroops;
        }

        void OnCityCalculateMaxTroops(City city, OverrideData<int> data)
        {
            if (!IsHostCity(city) || data == null)
                return;
            data.Value += value;
        }
    }

    /// <summary>
    /// 建筑特色：调整所属城池每月的治安变化（value 为绝对值，直接加到变化量上；
    /// 每月基础变化通常为负，填正数可减缓下降）。
    /// 接入事件：OnCitySecurityChangeOnMonthStart。
    /// </summary>
    public class BuildingFeatureCitySecurity : BuildingFeatureCityActionBase
    {
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            if (Building == null || value == 0)
                return;
            GameEvent.OnCitySecurityChangeOnMonthStart += OnCitySecurityChangeOnMonthStart;
        }

        public override void Clear()
        {
            GameEvent.OnCitySecurityChangeOnMonthStart -= OnCitySecurityChangeOnMonthStart;
        }

        void OnCitySecurityChangeOnMonthStart(City city, OverrideData<int> data)
        {
            if (!IsHostCity(city) || data == null)
                return;
            data.Value += value;
        }
    }

    /// <summary>
    /// 建筑特色：降低所属城池的研究资金消耗（value 为百分比，80 = 八折）。
    /// 接入事件：OnCityResearchCost。
    /// </summary>
    public class BuildingFeatureCityResearchCost : BuildingFeatureCityActionBase
    {
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            if (Building == null || value <= 0)
                return;
            GameEvent.OnCityResearchCost += OnCityResearchCost;
        }

        public override void Clear()
        {
            GameEvent.OnCityResearchCost -= OnCityResearchCost;
        }

        void OnCityResearchCost(City city, Person[] persons, Technique tech,
            OverrideData<int> gold, OverrideData<int> techniquePoint, OverrideData<int> turnCount)
        {
            if (!IsHostCity(city) || gold == null)
                return;
            gold.Value = gold.Value * value / 100;
        }
    }

    /// <summary>
    /// 建筑特色：提高所属城池的人才探索成功率（value 为百分比，100 = 不变）。
    /// 接入事件：OnCityJobSearchingWild。
    /// </summary>
    public class BuildingFeatureCitySearching : BuildingFeatureCityActionBase
    {
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            if (Building == null)
                return;
            GameEvent.OnCityJobSearchingWild += OnCityJobSearchingWild;
        }

        public override void Clear()
        {
            GameEvent.OnCityJobSearchingWild -= OnCityJobSearchingWild;
        }

        void OnCityJobSearchingWild(City city, int jobValue, Person person, OverrideData<int> result)
        {
            if (!IsHostCity(city) || result == null)
                return;
            result.Value = result.Value * value / 100;
        }
    }

    /// <summary>
    /// 建筑特色：提升建筑生产某类兵装时的产出数量。
    ///
    /// JSON 参数：
    ///   itemTypeId : 目标兵装 Id（Data/Common/ItemTypes.json）；0 = 所有兵装
    ///   storeKind  : 也可直接指定存储类别（设置后优先于 itemTypeId）
    ///   value      : 百分比加成（0 = 不变，50 = +50%）
    ///   scope      : 0 = 仅本建筑（默认），1 = 本城所有生产建筑
    /// 接入事件：OnBuildingProduceItem。
    /// </summary>
    public class BuildingFeatureProductBoost : BuildingFeatureCityActionBase
    {
        int storeKind;
        int scope;

        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);

            scope = p != null ? p.Value<int>("scope") : 0;

            int? explicitStoreKind = p != null ? p.Value<int?>("storeKind") : null;
            if (explicitStoreKind.HasValue)
            {
                storeKind = explicitStoreKind.Value;
            }
            else
            {
                int itemTypeId = p != null ? p.Value<int>("itemTypeId") : 0;
                if (itemTypeId > 0)
                {
                    Scenario scenario = Scenario.Cur;
                    ItemType itemType = scenario != null ? scenario.GetObject<ItemType>(itemTypeId) : null;
                    if (itemType != null)
                    {
                        storeKind = itemType.storeKind;
                    }
                    else
                    {
                        storeKind = itemTypeId;
                        Sango.Log.Warning($"*[建筑特色] 道具类型不存在：{itemTypeId}，按 storeKind={itemTypeId} 处理");
                    }
                }
            }

            if (Building == null || value == 0)
                return;
            GameEvent.OnBuildingProduceItem += OnBuildingProduceItem;
        }

        public override void Clear()
        {
            GameEvent.OnBuildingProduceItem -= OnBuildingProduceItem;
        }

        void OnBuildingProduceItem(BuildingBase building, int produceStoreKind, OverrideData<int> data)
        {
            if (data == null || building == null || !IsHostReady())
                return;
            if (storeKind > 0 && produceStoreKind != storeKind)
                return;

            if (scope == 0 && !(Building is City))
            {
                if (building != Building)
                    return;
            }
            else if (GetHostCity(building) != HostCity)
            {
                return;
            }

            data.Value = data.Value * (100 + value) / 100;
        }
    }

    /// <summary>
    /// 建筑特色：提高人口增长（value 为百分比，100 = 不变）。
    /// 接入事件：OnBuildingCalculatePopulationGain。
    /// 参数 scope：0 = 仅宿主建筑（默认），1 = 宿主所在城的全部建筑。
    /// </summary>
    public class BuildingFeatureCityPopulation : BuildingFeatureCityActionBase
    {
        int scope;

        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            scope = p != null ? p.Value<int>("scope") : 0;
            if (Building == null)
                return;
            GameEvent.OnBuildingCalculatePopulationGain += OnBuildingCalculatePopulationGain;
        }

        public override void Clear()
        {
            GameEvent.OnBuildingCalculatePopulationGain -= OnBuildingCalculatePopulationGain;
        }

        void OnBuildingCalculatePopulationGain(BuildingBase building, OverrideData<int> data)
        {
            if (data == null || !IsHostReady() || building == null)
                return;
            if (scope == 0 && !(Building is City))
            {
                if (building != Building)
                    return;
            }
            else if (GetHostCity(building) != HostCity)
            {
                return;
            }

            data.Value = data.Value * (100 + value) / 100;
        }
    }

    /// <summary>
    /// 建筑特色：提高建筑产出（value 为百分比，100 = 不变）。
    /// 接入事件：OnBuildingCalculateProduct。
    /// 参数 scope：0 = 仅宿主建筑（默认），1 = 宿主所在城的全部建筑。
    /// </summary>
    public class BuildingFeatureCityProduct : BuildingFeatureCityActionBase
    {
        int scope;

        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            scope = p != null ? p.Value<int>("scope") : 0;
            if (Building == null)
                return;
            GameEvent.OnBuildingCalculateProduct += OnBuildingCalculateProduct;
        }

        public override void Clear()
        {
            GameEvent.OnBuildingCalculateProduct -= OnBuildingCalculateProduct;
        }

        void OnBuildingCalculateProduct(BuildingBase building, OverrideData<int> data)
        {
            if (data == null || !IsHostReady() || building == null)
                return;
            if (scope == 0 && !(Building is City))
            {
                if (building != Building)
                    return;
            }
            else if (GetHostCity(building) != HostCity)
            {
                return;
            }

            data.Value = data.Value * (100 + value) / 100;
        }
    }
}
