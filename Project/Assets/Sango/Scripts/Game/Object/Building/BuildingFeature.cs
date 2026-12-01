using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Sango.Core.Action;

namespace Sango.Core
{
    /// <summary>
    /// 建筑特色类型（数据字段 type；只用于分类 / UI 图标选择，具体行为由 actionEntities 决定）。
    /// </summary>
    public enum BuildingFeatureType
    {
        /// <summary>额外资源收入（金 / 粮 / 技巧点，每 N 回合）</summary>
        ResourceIncome = 0,
        /// <summary>额外道具收入（每 N 回合）</summary>
        ItemIncome = 1,
        /// <summary>解锁可建造建筑</summary>
        UnlockBuilding = 2,
        /// <summary>光环效果（通常配置 BuildingImproveTroop* 类 Action）</summary>
        Aura = 3,
        /// <summary>
        /// 城池经济：金/粮收入百分比、粮食消耗、内政工作速度、研究费用、人才探索。
        /// Action：BuildingFeatureCityGoldHarvest / FoodHarvest / FoodCost / WorkSpeed / ResearchCost / Searching。
        /// </summary>
        CityEconomy = 4,
        /// <summary>
        /// 城防：耐久上限 / 回复 / 减伤、驻军兵力上限。
        /// Action：BuildingFeatureCityDurabilityLimit / DurabilityRecover / DurabilityReduce / TroopsLimit。
        /// </summary>
        CityDefense = 5,
        /// <summary>
        /// 治安：每月治安变化修正。
        /// Action：BuildingFeatureCitySecurity。
        /// </summary>
        CitySecurity = 6,
        /// <summary>
        /// 人口与产出：人口增长、建筑产出百分比。
        /// Action：BuildingFeatureCityPopulation / CityProduct。
        /// </summary>
        CityPopulation = 7,
        /// <summary>
        /// 驻军与部队：复用已有 BuildingImproveTroopAttack / Defence / FoodCost、
        /// BuildingAddTroopMorale / BuildingAddBuff / BuildingAura，无需新增 Action。
        /// </summary>
        Garrison = 8,
        /// <summary>
        /// 生产：提升建筑生产某类兵装的产出数量。
        /// Action：BuildingFeatureProductBoost（itemTypeId / storeKind + value%）。
        /// </summary>
        Production = 9,
    }

    /// <summary>
    /// 城池特色的收益归属方式。
    /// 只有把特色配置到城 / 关 / 港（<c>City.featureIds</c>）时才生效；
    /// 配置给建筑时忽略本字段，收益始终落在宿主建筑所属城池。
    /// 具体解析见 <see cref="City.ResolveFeatureBenefitCity"/>。
    /// </summary>
    public enum CityFeatureTargetType : int
    {
        /// <summary>
        /// 自动（默认，兼容旧数据）：
        /// 普通城加给自己；关 / 港加到所属城市；与所属城市不同势力时加到本势力首都。
        /// </summary>
        Auto = 0,
        /// <summary>只加到自己所在据点，不向所属城市转发。</summary>
        Self = 1,
        /// <summary>
        /// 加到所属城市（从属都市）；没有所属城市时加给自己；
        /// 与所属城市不同势力时加到本势力首都。
        /// </summary>
        BelongCity = 2,
    }

    /// <summary>
    /// 建筑特色条目。
    ///
    /// 数据文件：Data/Common/BuildingFeatures.json
    /// 建筑通过 BuildingType.featureIds（int[]）直接引用一个或多个特色条目；
    /// 建筑初始化时把这些条目的 Action 依次追加到 Building.actionList。
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public class BuildingFeature : SangoObject
    {
        /// <summary>特色类型（<see cref="BuildingFeatureType"/>）</summary>
        [JsonProperty] public int type;

        /// <summary>效果说明（UI 展示；为空时界面回退显示 Name）</summary>
        [JsonProperty] public string description;

        /// <summary>图标资源名 / 路径（供界面显示，空则用默认图标）</summary>
        [JsonProperty] public string icon;

        /// <summary>
        /// 城池特色的收益归属（<see cref="CityFeatureTargetType"/>）。
        /// 仅当本特色配置在 <c>City.featureIds</c> 上时生效；0 = 自动（按所属城市 / 势力判定）。
        /// 配置在建筑上时忽略本字段（收益始终归宿主建筑所属城）。
        /// </summary>
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public int cityTargetType;

        /// <summary>
        /// 特色 Action 列表；建筑初始化时按顺序追加到 Building.actionList。
        /// 例：{"class":"BuildingFeatureResourceIncome","resourceType":0,"value":300,"intervalTurns":3}
        /// </summary>
        [JsonProperty] public JArray actionEntities;

        /// <summary>
        /// 该特色解锁的可建造建筑类型 Id 列表。
        /// 与目标 BuildingType.needFeatureIds 配合使用：目标建筑要求城市里存在对应特色。
        /// </summary>
        [JsonProperty] public int[] unlockBuildingTypeIds;

        /// <summary>
        /// 本特色是否解锁指定建筑类型。
        /// </summary>
        /// <param name="buildingTypeId">目标建筑类型 Id</param>
        /// <returns>解锁返回 true</returns>
        public bool UnlocksBuilding(int buildingTypeId)
        {
            if (buildingTypeId <= 0 || unlockBuildingTypeIds == null)
                return false;
            for (int i = 0; i < unlockBuildingTypeIds.Length; i++)
            {
                if (unlockBuildingTypeIds[i] == buildingTypeId)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 把本特色的 Action 实例化并追加到宿主动作列表。
        /// 宿主既可以是普通 <see cref="Building"/>，也可以是城 / 关 / 港（<see cref="City"/>），
        /// 两者都继承 <see cref="BuildingBase"/>。
        /// </summary>
        /// <param name="list">宿主动作列表</param>
        /// <param name="building">宿主建筑 / 据点</param>
        public void InitActions(List<ActionBase> list, BuildingBase building)
        {
            if (list == null || actionEntities == null)
                return;

            for (int i = 0; i < actionEntities.Count; i++)
            {
                JObject node = actionEntities[i] as JObject;
                if (node == null)
                    continue;

                ActionBase action = ActionBase.Create(node.Value<string>("class"));
                if (action == null)
                {
                    Sango.Log.Warning($"*[建筑特色]{Name} 的 Action 类未注册：{node.Value<string>("class")}");
                    continue;
                }
                action.Init(node, building);
                list.Add(action);
            }
        }
    }
}
