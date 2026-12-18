using Sango.Core.Player;
using System.Collections.Generic;
using UnityEngine.UI;

using Sango.Core;

namespace Sango.UI
{
    public class UIForceInformation : UGUIWindow
    {
        public Text windiwTitle;

        public Toggle[] tabs;

        public UIObjectList uIObjectList;

        // base info
        public UIPersonItem leaderPersonItems;
        public UIPersonItem counsellorPersonItems;
        public UIStatusItem leaderStatusItem;

        public Image colorImg;
        public UITextField nameLabel;
        public UITextField techniquePointLabel;
        public UITextField intelligenceLabel;

        public UITextField countryLabel;
        public UITextField dukeLabel;
        public UITextField emperorLabel;
        public UITextField corpsCountLabel;
        public UITextField cityCountLabel;
        public UITextField personCountLabel;


        // state
        public UIScenarioCityMap scenarioCityMap;
        public UITextField goldLabel;
        public UITextField foodLabel;
        public UITextField troopsLabel;
        public UITextField gold_costLabel;
        public UITextField food_costLabel;
        public UITextField gold_gainLabel;
        public UITextField food_gainLabel;
        public UITextField gold_wonderLabel;
        public UITextField food_wonderLabel;
        public UITextField gold_enoughLabel;
        public UITextField food_enoughLabel;

        public UITextField stopwarLabel;
        public UITextField relationshipLabel;
        public UITextField friendlyLabel;

        // item
        public UIBuildingTypeItem boatItem;
        public UIBuildingTypeItem itemObject;
        CreatePool<UIBuildingTypeItem> itemPool;

        // building
        public UIBuildingTypeItem buildingItemObject;
        public UITextField buildingNumLabel;
        CreatePool<UIBuildingTypeItem> buildingPool;

        Force Target;
        ForceInformation currentSystem;

        bool state_inited = false;
        bool items_inited = false;
        bool buildings_inited = false;
        public int showTab = 0;

        public Button troop_btn;
        public Button port_gate_btn;
        public Button corps_btn;

        List<Corps> corpsList = new List<Corps>();
        List<Person> personList = new List<Person>();
        List<City> cityList = new List<City>();
        List<City> portgateList = new List<City>();
        List<Troop> troopList = new List<Troop>();

        protected override void Awake()
        {
            buildingPool = new CreatePool<UIBuildingTypeItem>(buildingItemObject);
            itemPool = new CreatePool<UIBuildingTypeItem>(itemObject);
        }

        public override void OnOpen(params object[] objects)
        {
            showTab = 0;
            currentSystem = objects[0] as ForceInformation;
            Target = currentSystem.Target;
            uIObjectList.Init(currentSystem.all_objects, ForceSortFunction.SortByName, OnObjectSelected);
            uIObjectList.SelectDefaultObject(Target);
            windiwTitle.text = currentSystem.Name;
            tabs[0].isOn = true;
            Show(Target);
        }

        void OnObjectSelected(int index)
        {
            Show(currentSystem.all_objects[index] as Force);
        }

        int gold = 0, goldGain = 0, goldWonder = 0, goldCost = 0;
        int food = 0, foodGain = 0, foodWonder = 0, foodCost = 0;
        int troops = 0;
        ItemStore itemStore = new ItemStore();
        Dictionary<int, int> buildingCountMap = new Dictionary<int, int>();
        int buildingCount;
        int interiorCellCount;

        int GetBuildingNumber(int buildingKindId)
        {
            int count;
            if (buildingCountMap.TryGetValue(buildingKindId, out count))
                return count;
            return 0;
        }

        public void Show(Force force)
        {
            Target = force;
            bool hideDetail = !FogIntel.CanSeeForceDetail(force);
            state_inited = false;
            items_inited = false;
            buildings_inited = false;

            corpsList.Clear();
            personList.Clear();
            cityList.Clear();
            portgateList.Clear();
            troopList.Clear();

            nameLabel.text = force.Name;
            leaderPersonItems.SetPerson(force.mGovernor);
            leaderStatusItem.SetPerson(force.mGovernor);
            counsellorPersonItems.SetPerson(hideDetail ? null : force.mCounsellor);
            intelligenceLabel.text = hideDetail ? FogIntel.Unknown : force.mCounsellor?.Intelligence.ToString() ?? "-";

            colorImg.color = force.mFlag.color;
            techniquePointLabel.text = hideDetail ? FogIntel.Unknown : force.TechniquePoint.ToString();

            interiorCellCount = 0;
            buildingCount = 0;
            gold = 0;
            goldGain = 0;
            goldWonder = 0;
            goldCost = 0;
            food = 0;
            foodGain = 0;
            foodWonder = 0;
            foodCost = 0;
            troops = 0;
            itemStore.Clear();
            buildingCountMap.Clear();
            Scenario scenario = Scenario.Cur;
            scenario.citySet.ForEach(city =>
            {
                if (city.BelongForce == force)
                {
                    if (FogIntel.GetCityVisibility(city) == FogVisibility.Unexplored) return;
                    if (city.IsCity()) cityList.Add(city);
                    else portgateList.Add(city);
                    if (hideDetail) return;

                    gold += city.gold;
                    goldGain += city.totalGainGold;
                    goldCost += city.GoldCost(scenario);
                    troops += city.troops;
                    food += city.food;
                    foodGain += city.totalGainFood;
                    foodCost += city.FoodCost(scenario);
                    interiorCellCount += city.InteriorCellCount;
                    buildingCount += city.GetInteriorCellUsedCount();
                    itemStore.Add(city.itemStore);

                    foreach (var k in city.buildingCountMap.Keys)
                    {
                        if(!buildingCountMap.ContainsKey(k))
                            buildingCountMap.Add(k, 0);
                        buildingCountMap[k] += city.buildingCountMap[k];
                    }

                    goldWonder = goldCost * 10;
                    foodWonder = foodCost * 20;
                }
            });

            scenario.personSet.ForEach(person =>
            {
                if (person.BelongForce == force && FogIntel.CanSeePersonRealtime(person))
                {
                    personList.Add(person);
                }
            });

            scenario.troopsSet.ForEach(person =>
            {
                if (person.BelongForce == force && FogIntel.CanSeeTroop(person))
                {
                    troopList.Add(person);
                }
            });

            scenario.corpsSet.ForEach(person =>
            {
                if (!hideDetail && person.BelongForce == force)
                {
                    corpsList.Add(person);
                }
            });


            // TODO: 皇帝 —— 本工程尚未实现「拥立皇帝」系统（原版 koutei 表 + 禅让/篡夺事件）
            emperorLabel.text = "--";
            // 国号：按 force.NationId 从 Nations 表解析（对齐 Open311 `force->nation_id`）
            countryLabel.text = force.Nation != null ? force.Nation.Name : "--";
            // 爵位：沿用已有的 force.Title
            dukeLabel.text = force.Title != null ? force.Title.Name : "--";

            corpsCountLabel.text = hideDetail ? FogIntel.Unknown : corpsList.Count.ToString();
            cityCountLabel.text = cityList.Count.ToString();
            personCountLabel.text = hideDetail ? FogIntel.Unknown : personList.Count.ToString();

            // 三个"下钻"按钮的可用性：没有内容就置灰，避免点了弹空列表
            // （军团 / 港关 / 部队；与列表数据同源，见各自的 List 字段）
            corps_btn.interactable = !hideDetail && corpsList.Count > 0;
            port_gate_btn.interactable = portgateList.Count > 0;
            troop_btn.interactable = troopList.Count > 0;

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
            }
        }

        void UpdateStateContent()
        {
            if (state_inited) return;
            state_inited = true;
            Force force = Target;
            Scenario scenario = Scenario.Cur;
            scenarioCityMap.Show(scenario, force);


            if (FogIntel.CanSeeForceDetail(force))
            {
                goldLabel.text = gold.ToString();
                foodLabel.text = food.ToString();
                troopsLabel.text = troops.ToString();

                gold_costLabel.text = goldCost.ToString();
                food_costLabel.text = foodCost.ToString();
                gold_gainLabel.text = goldGain.ToString();
                food_gainLabel.text = foodGain.ToString();

                gold_wonderLabel.text = goldWonder.ToString();
                food_wonderLabel.text = foodWonder.ToString();
                gold_enoughLabel.text = "";
                food_enoughLabel.text = "";
            }
            else
            {
                goldLabel.text = foodLabel.text = troopsLabel.text = FogIntel.Unknown;
                gold_costLabel.text = food_costLabel.text = gold_gainLabel.text = food_gainLabel.text = FogIntel.Unknown;
                gold_wonderLabel.text = food_wonderLabel.text = gold_enoughLabel.text = food_enoughLabel.text = FogIntel.Unknown;
            }

            stopwarLabel.text = "--";
            // 【对齐原版显示】原先直接输出 raw 关系值（-5000~5000），玩家无法判断远近。
            // 原版是 0~100 的友好度 + 五档文字（险恶 / 不和 / 中立 / 好意 / 亲密）。
            Force curForce = scenario.CurRunForce;
            int like = (curForce != null) ? force.GetLike(curForce) : DiplomacyRules.DefaultLike;
            relationshipLabel.text = DiplomacyRules.FormatLike(like);
            friendlyLabel.text = "--";
        }

        void UpdateItemsContent()
        {
            if (items_inited) return;
            items_inited = true;
            itemPool.Reset();
            bool hideDetail = !FogIntel.CanSeeForceDetail(Target);
            boatItem?.gameObject.SetActive(!hideDetail);
            if (hideDetail) return;
            List<ItemType> ItemTypes = Target.createdItemTypes;
            int len = ItemTypes.Count;
            for (int i = 0; i < len; i++)
            {
                ItemType itemType = ItemTypes[i];
                int totalNum = itemStore.GetNumber(itemType);
                if (itemType.storeKind == (int)ItemStoreKindType.Boat)
                {
                    boatItem.SetItemType(itemType).SetIndex(i).SetNum(totalNum);
                }
                else
                {
                    UIBuildingTypeItem forceBuildingSlot = itemPool.Create();
                    forceBuildingSlot.SetItemType(itemType).SetIndex(i).SetNum(totalNum);
                }
            }
        }

        void UpdateBuildingsContent()
        {
            if (buildings_inited) return;
            buildings_inited = true;
            buildingPool.Reset();
            if (!FogIntel.CanSeeForceDetail(Target))
            {
                buildingNumLabel.text = FogIntel.Unknown;
                return;
            }
            buildingNumLabel.text = $"{buildingCount}/{interiorCellCount}";
            List<BuildingType> canBuildBuildingType = new List<BuildingType>();
            Scenario.Cur.CommonData.BuildingTypes.ForEach(x =>
            {
                if (x.IsIntrior && x.level == 1 && x.IsValid(Target) && x.canBuild)
                {
                    canBuildBuildingType.Add(x);
                }
            });

            foreach (var buildingType in canBuildBuildingType)
            {
                UIBuildingTypeItem item = buildingPool.Create();
                int buildingNum = GetBuildingNumber(buildingType.kind);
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

        /// <summary>
        /// 打开「军团」一览：用军团选择器列出当前势力下的所有军团（只读）。
        ///
        /// 【数据来源】复用 <see cref="Show"/> 里已经按势力筛好的 <c>corpsList</c>
        /// （与界面上"军团数"标签同源，避免再遍历一遍 corpsSet 造成两处口径）。
        ///
        /// 【为什么是只读】势力情报是"看"的窗口：军团按钮只用来核对编制（都督 / 城数 / 兵力 / 金粮），
        /// 不承担新建 / 重编军团的职责（那些在君主 → 军团命令里）。
        /// 因此传 browseOnly（无勾选列、无确定按钮）+ hideSortGroups（列固定，不显示一排分组表卡）。
        ///
        /// 【列定义】直接用 <see cref="CorpsSortFunction.DefaultSortList"/>：
        /// 军团 / 都督 / 都市 / 武将 / 士兵 / 资金 / 粮食，正好是一张编制总览表。
        /// </summary>
        public void OnCorpsButton()
        {
            // 势力没有军团（异常数据 / 已灭亡势力）时不弹空列表
            if (Target == null || corpsList.Count == 0)
                return;

            CorpsSelectSystem selectSystem = GameSystem.GetSystem<CorpsSelectSystem>();
            if (selectSystem == null)
            {
                Sango.Log.Error("势力情报：CorpsSelectSystem 未注册，无法打开军团列表");
                return;
            }

            selectSystem.Start(
                corpsList,
                new List<Corps>(),   // 没有预选项：这是浏览，不是选择
                0,                   // limit = 0 → 不进点选模式
                null,                // 只读：不产生选择结果
                CorpsSortFunction.DefaultSortList,
                $"军团（{Target.Name}）",
                true,                // browseOnly
                true);               // hideSortGroups
        }

        /// <summary>
        /// 打开「国库」预览：列出当前势力国库里的宝物 / 装备（名字 / 品级 / 数量 / 能力加成 / 说明）。
        ///
        /// 与情报菜单「国库」、城市菜单「势力 / 国库」共用同一个入口
        /// <see cref="ForceTreasuryInformation.Open"/>，这里只是换了个视角势力。
        /// </summary>
        public void OnTreasureButton()
        {
            if (!FogIntel.CanSeeForceDetail(Target))
                return;
            ForceTreasuryInformation.Open(Target);
        }

        public void OnCityButton()
        {
            if (cityList.Count == 0) return;
            List<City> result_list = new List<City>();
            CitySelectSystem portGateSelectSystem = GameSystem.GetSystem<CitySelectSystem>();
            portGateSelectSystem.Start(
                cityList,
                result_list, 1, OnCitySelected, null, null);
            portGateSelectSystem.donotFinishThisSystem = true;
        }

        void OnCitySelected(List<City> objList)
        {
            if (objList.Count == 0) return;
            List<SangoObject> result_list = new List<SangoObject>();
            result_list.AddRange(cityList);
            GameSystem.GetSystem<CityInformation>().Start(objList[0], result_list);
        }

        public void OnPortGateButton()
        {
            List<City> result_list = new List<City>();
            PortGateSelectSystem portGateSelectSystem = GameSystem.GetSystem<PortGateSelectSystem>();
            portGateSelectSystem.Start(
                portgateList,
                result_list, 1, OnPortGateSelected, null, null);
            portGateSelectSystem.donotFinishThisSystem = true;
        }

        void OnPortGateSelected(List<City> port_gate)
        {
            if (port_gate.Count == 0) return;
            List<SangoObject> result_list = new List<SangoObject>();
            result_list.AddRange(portgateList);
            GameSystem.GetSystem<PortGateInformation>().Start(port_gate[0], result_list);
        }

        public void OnTroopButton()
        {
            List<Troop> result_list = new List<Troop>();
            TroopSelectSystem troopSelectSystem = GameSystem.GetSystem<TroopSelectSystem>();
            troopSelectSystem.Start(
                troopList,
                result_list, 1, OnTroopSelected, null, null);
            troopSelectSystem.donotFinishThisSystem = true;
        }

        void OnTroopSelected(List<Troop> person_list)
        {
            if (person_list.Count == 0) return;
            List<SangoObject> result_list = new List<SangoObject>();
            result_list.AddRange(troopList);
            GameSystem.GetSystem<TroopInformation>().Start(person_list[0], result_list);
        }

        public void OnPersonButton()
        {
            if (personList.Count == 0) return;
            List<Person> result_list = new List<Person>();
            PersonSelectSystem personSelectSystem = GameSystem.GetSystem<PersonSelectSystem>();
            personSelectSystem.Start(
                personList,
                result_list, 1, OnPersonSelected, null, null);
            personSelectSystem.donotFinishThisSystem = true;
        }

        void OnPersonSelected(List<Person> person_list)
        {
            if (person_list.Count == 0) return;
            List<SangoObject> result_list = new List<SangoObject>();
            result_list.AddRange(personList);
            GameSystem.GetSystem<PersonInformation>().Start(person_list[0], result_list);
        }

        /// <summary>
        /// 打开「外交情报」：以当前正在查看的势力为视角，
        /// 用势力选择器列出其它存活势力与它的关系、盟约（同盟 / 停战）及剩余回合。
        ///
        /// 【为什么入口在这里】prefab `window_information_force` 上的「外交」按钮
        /// 一直绑着本方法，但方法体是空的（历史遗留），玩家点了没有任何反应。
        /// 外交情报正好是"把一个势力作为视角展开外交关系"，与这个按钮的语义一致。
        /// </summary>
        public void OnDiplomacyButton()
        {
            if (Target == null)
                return;
            ForceDiplomacyInformation.Open(Target);
        }

        /// <summary>
        /// 打开「技巧表」：把当前正在查看的势力带给 <see cref="ForceTechniqueInformation"/>，
        /// 那边左侧仍列出全势力，默认选中这一个。
        /// </summary>
        public void OnTechniqueButton()
        {
            if (Target == null)
                return;
            GameSystem.GetSystem<ForceTechniqueInformation>().Start(Target);
        }

        /// <summary>
        /// 打开「能力表」：把当前正在查看的势力带给 <see cref="ForceAbilityInformation"/>，
        /// 那边左侧仍列出全势力，默认选中这一个。
        /// </summary>
        public void OnAabilityButton()
        {
            if (Target == null)
                return;
            GameSystem.GetSystem<ForceAbilityInformation>().Start(Target);
        }

        /// <summary>
        /// 打开势力编辑（window_edit_force）。
        ///
        /// 编辑窗口自带左侧势力列表，因此这里只把"当前查看的势力"作为默认选中项传过去；
        /// 系统栈会把本窗口 OnExit 隐藏，编辑窗口返回时再 OnBack 恢复。
        /// </summary>
        public void OnEdit()
        {
            if (Target == null)
            {
                Log.Warning("势力情报：目标势力为空，无法打开编辑");
                return;
            }

            ForceEdit edit = GameSystem.GetSystem<ForceEdit>();
            if (edit == null)
            {
                Log.Warning("势力情报：ForceEdit 系统不存在，无法打开编辑");
                return;
            }

            edit.Start(Target);
        }
    }
}
