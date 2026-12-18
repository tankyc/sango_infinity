using Sango.Core.Player;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

using Sango.Core;
using Sango.Tools;

namespace Sango.UI
{
    public class UICityInformation : UGUIWindow
    {
        public Text windiwTitle;

        public Toggle[] tabs;

        public UIObjectList uIObjectList;

        public UIPersonItem cityLeaderPersonItems;
        public UIStatusItem cityLeaderStatusItem;

        public UITextField cityNameLabel;

        public UITextField forceNameLabel;
        public UITextField cityPersonCountLabel;
        public UITextField corpsNameLabel;
        public UITextField captiveCountLabel;
        public UITextField wildCountLabel;
        public UITextField emperorLabel;
        // feature
        public UITextField cityFeatureLabel;
        CreatePool<UITextField> cityFeatureObjectPool;

        public UIScenarioCityMap scenarioCityMap;
        public UITextField goldLabel;
        public UITextField foodLabel;
        public UITextField troopsLabel;
        public UITextField gold_costLabel;
        public UITextField food_costLabel;
        public UITextField moraleLabel;
        public UITextField gold_gainLabel;
        public UITextField food_gainLabel;
        public UITextField gold_wonderLabel;
        public UITextField food_wonderLabel;
        public UITextField gold_enoughLabel;
        public UITextField food_enoughLabel;
        public UITextField warLabel;
        public UITextField durabilityLabel;
        public UITextField empty_fieldLabel;
        public UITextField securityLabel;
        public UITextField bussinessLabel;
        public UITextField featureLabel;
        public Button[] disaster_icon_list;

        public UIBuildingTypeItem boatItem;
        public UIBuildingTypeItem itemObject;
        CreatePool<UIBuildingTypeItem> itemPool;

        public UIBuildingTypeItem buildingItemObject;
        public UITextField buildingNumLabel;
        CreatePool<UIBuildingTypeItem> buildingPool;

        City Target;
        CityInformation currentSystem;

        bool state_inited = false;
        bool items_inited = false;
        bool buildings_inited = false;
        bool feature_inited = false;

        public int showTab = 0;

        public Button port_gate_btn;
        public Button troop_btn;
        public Button person_btn;
        public Button captive_btn;
        List<Person> personList = new List<Person>();
        List<Troop> troopList = new List<Troop>();

        protected override void Awake()
        {
            buildingPool = new CreatePool<UIBuildingTypeItem>(buildingItemObject);
            itemPool = new CreatePool<UIBuildingTypeItem>(itemObject);
            cityFeatureObjectPool = new CreatePool<UITextField>(cityFeatureLabel);
        }

        public override void OnOpen(params object[] objects)
        {
            showTab = 0;
            currentSystem = objects[0] as CityInformation;
            Target = currentSystem.Target;
            uIObjectList.Init(currentSystem.all_objects, CitySortFunction.SortByName, OnObjectSelected);
            uIObjectList.SelectDefaultObject(Target);
            windiwTitle.text = currentSystem.Name;
            tabs[0].isOn = true;
            Show(Target);
        }

        void OnObjectSelected(int index)
        {
            Show(currentSystem.all_objects[index] as City);
        }

        /// <summary>
        /// 窗口刷新 - 子窗口(城市编辑等)返回后重新读取并显示当前城池的数据
        /// </summary>
        public override void OnRefresh()
        {
            if (Target != null)
            {
                Show(Target);
            }
        }

        public void Show(City city)
        {
            Target = city;
            bool hideDetail = !FogIntel.CanSeeCityDetail(city);
            state_inited = false;
            items_inited = false;
            buildings_inited = false;
            feature_inited = false;

            cityNameLabel.text = city.Name;
            cityLeaderPersonItems.SetPerson(hideDetail ? null : city.Leader);
            cityLeaderStatusItem.SetPerson(hideDetail ? null : city.Leader);

            forceNameLabel.text = CitySortFunction.SortByBelongForce.GetValueStr(city);
            cityPersonCountLabel.text = hideDetail ? FogIntel.Unknown : CitySortFunction.SortByAllPersonCountInfo.GetValueStr(city);
            corpsNameLabel.text = hideDetail ? FogIntel.Unknown : CitySortFunction.SortByBelongCorps.GetValueStr(city);
            captiveCountLabel.text = hideDetail ? FogIntel.Unknown : CitySortFunction.SortByCaptiveCount.GetValueStr(city);
            if (city.IsCity())
                wildCountLabel.text = hideDetail ? FogIntel.Unknown : CitySortFunction.SortByWildCount.GetValueStr(city);

            port_gate_btn.interactable = GetExploredPortGates().Count > 0;
            troop_btn.interactable = !hideDetail && city.allTroops.Count > 0;
            person_btn.interactable = !hideDetail && city.allPersons.Count > 0;
            captive_btn.interactable = !hideDetail && city.captiveList.Count > 0;

            if (city.IsCity())
            {
                // TODO: 皇帝
                emperorLabel.text = "";
            }
            else
            {
                // TODO: 皇帝
                emperorLabel.text = city.BelongCity.Name;
            }
            switch (showTab)
            {
                case 0:
                    UpdateStateContent();
                    break;
                case 1:
                    UpdateItemsContent();
                    break;
                case 2:
                    UpdateBuildingsContent();
                    break;
                case 3:
                    UpdateFeatureContent();
                    break;
            }
        }

        void UpdateStateContent()
        {
            if (state_inited) return;
            state_inited = true;
            City city = Target;
            Scenario scenario = Scenario.Cur;
            scenarioCityMap.Show(scenario, city);
            if (!FogIntel.CanSeeCityDetail(city))
            {
                goldLabel.text = foodLabel.text = troopsLabel.text = FogIntel.Unknown;
                gold_costLabel.text = food_costLabel.text = gold_gainLabel.text = food_gainLabel.text = FogIntel.Unknown;
                gold_wonderLabel.text = food_wonderLabel.text = gold_enoughLabel.text = food_enoughLabel.text = FogIntel.Unknown;
                moraleLabel.text = warLabel.text = durabilityLabel.text = FogIntel.Unknown;
                empty_fieldLabel.text = securityLabel.text = bussinessLabel.text = FogIntel.Unknown;
                return;
            }
            goldLabel.text = $"{city.gold}/{city.GoldLimit}";
            foodLabel.text = $"{city.food}/{city.FoodLimit}";
            troopsLabel.text = $"{city.troops}/{city.TroopsLimit}";
            moraleLabel.text = $"{city.morale}/{city.MaxMorale}";

            gold_costLabel.text = city.GoldCost(scenario).ToString();
            food_costLabel.text = city.FoodCost(scenario).ToString();
            gold_gainLabel.text = city.totalGainGold.ToString();
            food_gainLabel.text = city.totalGainFood.ToString();

            gold_wonderLabel.text = "";
            food_wonderLabel.text = "";
            gold_enoughLabel.text = "";
            food_enoughLabel.text = "";

            warLabel.text = city.EnemyCount > 0 ? GameDefine.o : GameDefine.x;
            durabilityLabel.text = $"{city.durability}/{city.DurabilityLimit}";
            empty_fieldLabel.text = $"{city.InteriorCellCount - city.GetInteriorCellUsedCount()}/{city.InteriorCellCount}";
            securityLabel.text = city.security.ToString();
            bussinessLabel.text = CitySortFunction.SortByHasBusiness.GetValueStr(city);
            //featureLabel.text = city.security.ToString();
            //disaster_icon_list.text = city.security.ToString();
        }

        void UpdateItemsContent()
        {
            if (items_inited || itemPool == null || Target.BelongForce == null) return;
            items_inited = true;
            itemPool.Reset();
            bool hideDetail = !FogIntel.CanSeeCityDetail(Target);
            boatItem?.gameObject.SetActive(!hideDetail);
            if (hideDetail) return;
            List<ItemType> ItemTypes = Target.BelongForce.createdItemTypes;
            int len = ItemTypes.Count;
            for (int i = 0; i < len; i++)
            {
                ItemType itemType = ItemTypes[i];
                int totalNum = Target.itemStore.GetNumber(itemType);
                if (itemType.storeKind == (int)ItemStoreKindType.Boat)
                {
                    boatItem.SetItemType(itemType).SetIndex(i).SetNum(totalNum);
                }
                else
                {
                    UIBuildingTypeItem cityBuildingSlot = itemPool.Create();
                    cityBuildingSlot.SetItemType(itemType).SetIndex(i).SetNum(totalNum);
                }
            }
        }

        void UpdateBuildingsContent()
        {
            if (buildings_inited) return;
            buildings_inited = true;
            City city = Target;
            buildingPool.Reset();
            if (!FogIntel.CanSeeCityDetail(Target))
            {
                buildingNumLabel.text = FogIntel.Unknown;
                return;
            }
            buildingNumLabel.text = $"{city.InteriorCellCount - city.GetInteriorCellUsedCount()}/{city.InteriorCellCount}";
            List<BuildingType> canBuildBuildingType = new List<BuildingType>();
            Scenario.Cur.CommonData.BuildingTypes.ForEach(x =>
            {
                if (x.IsIntrior && x.level == 1 && x.IsValid(Target.BelongForce) && x.canBuild)
                {
                    canBuildBuildingType.Add(x);
                }
            });

            foreach (var buildingType in canBuildBuildingType)
            {
                UIBuildingTypeItem item = buildingPool.Create();
                int buildingNum = city.GetBuildingNumber(buildingType.kind);
                if (buildingNum > 0)
                {
                    item.SetBuildingType(buildingType).nameLabel.text = $"{buildingType.Name}（{buildingNum}）";
                    item.SetValid(true);
                }
                else
                {
                    item.SetBuildingType(buildingType).nameLabel.text = $"{buildingType.Name}";
                    item.SetValid(false);
                }
            }

        }

        void UpdateFeatureContent()
        {
            if (feature_inited) return;
            feature_inited = true;

            cityFeatureObjectPool.Reset();

            City city = Target;
            if (city == null)
                return;

            SangoObjectList<BuildingFeature> features = city.GetFeatures();
            if (features == null || features.Count == 0)
            {
                AddEmptyFeatureItem();
                return;
            }

            for (int i = 0; i < features.Count; i++)
            {
                BuildingFeature feature = features[i];
                if (feature == null)
                    continue;

                AddFeatureItem(feature);
            }
        }

        /// <summary>没有特性时补一行“无”。</summary>
        void AddEmptyFeatureItem()
        {
            UITextField item = cityFeatureObjectPool.Create();
            if (item == null)
                return;

            item.text = "无";
            item.SetTitle(string.Empty);
            if (item.image != null)
                item.image.enabled = false;
            item.transform.SetAsLastSibling();
        }

        /// <summary>向特性页追加一行：图标 + 效果说明，副标题显示特性名。</summary>
        void AddFeatureItem(BuildingFeature feature)
        {
            UITextField item = cityFeatureObjectPool.Create();
            if (item == null)
                return;

            string name = string.IsNullOrEmpty(feature.Name) ? $"特性{feature.Id}" : feature.Name;
            bool hasDescription = !string.IsNullOrEmpty(feature.description);

            // 主文本显示效果说明；没有说明时回退显示特性名，避免空白行。
            item.text = name;
            item.SetTitle(hasDescription ? feature.description : name);

            // image 展示特性图标；资源缺失时隐藏，避免留下模板占位图。
            UnityEngine.Sprite icon = GameRenderHelper.LoadBuildingFeatureSprite(feature.icon, feature.Id);
            if (item.image != null)
            {
                item.image.sprite = icon;
                item.image.enabled = icon != null;
                item.image.preserveAspect = true;
            }
            item.transform.SetAsLastSibling();
        }

        public void OnCancel()
        {
            currentSystem.Back();
        }

        public void OnCityStateTab(bool b)
        {
            if (b)
            {
                showTab = 0; 
                UpdateStateContent();
            }
        }

        public void OnCityItemsTab(bool b)
        {
            if (b)
            {
                showTab = 1;
                UpdateItemsContent();
            }
        }

        public void OnCityBuildingsTab(bool b)
        {
            if (b)
            {
                showTab = 2;
                UpdateBuildingsContent();
            }
        }

        public void OnCityFeatureTab(bool b)
        {
            if (b)
            {
                showTab = 3;
                UpdateFeatureContent();
            }
        }

        List<City> GetExploredPortGates()
        {
            var results = new List<City>();
            results.AddRange(Target.portList);
            results.AddRange(Target.gateList);
            results.RemoveAll(pg => FogIntel.GetCityVisibility(pg) == FogVisibility.Unexplored);
            return results;
        }

        public void OnPortGateButton()
        {
            List<City> port_gate_list = GetExploredPortGates();

            if (port_gate_list.Count == 0) return;

            List<City> result_list = new List<City>() { port_gate_list[0] };
            PortGateSelectSystem portGateSelectSystem = GameSystem.GetSystem<PortGateSelectSystem>();
            portGateSelectSystem.Start(
                port_gate_list,
                result_list, 1, OnPortGateSelected, null, null);
            portGateSelectSystem.donotFinishThisSystem = true;
        }

        void OnPortGateSelected(List<City> port_gate)
        {
            if (port_gate.Count == 0) return;
            List<SangoObject> port_gate_list = new List<SangoObject>();
            port_gate_list.AddRange(GetExploredPortGates());
            GameSystem.GetSystem<PortGateInformation>().Start(port_gate[0], port_gate_list);
        }

        public void OnTroopButton()
        {
            troopList.Clear();
            troopList.AddRange(Target.allTroops);
            troopList.RemoveAll(t => !FogIntel.CanSeeTroop(t));
            if (troopList.Count == 0) return;
            List<Troop> result_list = new List<Troop>();
            TroopSelectSystem troopSelectSystem = GameSystem.GetSystem<TroopSelectSystem>();
            troopSelectSystem.Start(
                troopList,
                result_list, 1, OnTroopSelected, null, null);
            troopSelectSystem.donotFinishThisSystem = true;
        }

        void OnTroopSelected(List<Troop> person_list)
        {
            if (person_list == null || person_list.Count == 0)
                return;

            List<SangoObject> object_list = new List<SangoObject>();
            object_list.AddRange(troopList);
            GameSystem.GetSystem<TroopInformation>().Start(person_list[0], object_list);
        }

        public void OnPersonButton()
        {
            personList.Clear();
            Target.allPersons.ForEach(x =>
            {
                personList.Add(x);
            });
            personList.AddRange(Target.wildPersons);
            List<Person> result_list = new List<Person>();
            PersonSelectSystem personSelectSystem = GameSystem.GetSystem<PersonSelectSystem>();
            personSelectSystem.Start(
                personList,
                result_list, 1, OnPersonSelected, null, null);
            personSelectSystem.donotFinishThisSystem = true;
        }

        public void OnCaptiveButton()
        {
            personList.Clear();
            Target.captiveList.ForEach(x =>
            {
                personList.Add(x);
            });
            List<Person> result_list = new List<Person>();
            PersonSelectSystem personSelectSystem = GameSystem.GetSystem<PersonSelectSystem>();
            personSelectSystem.Start(
                personList,
                result_list, 1, OnPersonSelected, null, null);
            personSelectSystem.donotFinishThisSystem = true;
        }

        void OnPersonSelected(List<Person> person_list)
        {
            if (person_list.Count <= 0)
                return;

            List<SangoObject> object_list = new List<SangoObject>();
            object_list.AddRange(personList);
            GameSystem.GetSystem<PersonInformation>().Start(person_list[0], object_list);
        }

        public void OnEdit()
        {
            GameSystem.GetSystem<CityEdit>().Start(Target);
        }
    }
}
