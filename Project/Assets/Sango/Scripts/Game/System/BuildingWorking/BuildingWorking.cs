using Sango.Core.Player;
using Sango.Core.Tools;
using Sango.Render;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace Sango.Core
{
    /// <summary>
    /// 建筑工作模块
    /// 可指派武将到建筑工作以提升建筑的功能产出
    /// </summary>
    [GameSystem(order = 100)]
    public class BuildingWorking : GameSystem
    {
        public Building TargetBuilding { get; set; }
        public City TargetCity { get; set; }

        public List<ObjectSortTitle>[] customTitleList;
        public string customTitleName;
        public string windowName = "window_building_work_set";

        // 基于经典产出的比例
        int classiceGainFactor = 5;

        /// <summary>
        /// 当前内政方式：0 = 工作内政（工作制），1 = 经典内政。**全局唯一只读入口**。
        ///
        /// 与实例字段 <see cref="selectedWorkingType"/> 由后者的 setter 保持同步，
        /// 供 AI / 系统在不持有 BuildingWorking 实例时读取
        /// （例如建筑规划的目标构成按模式分档、诊断日志标注当前模式）。
        ///
        /// 【注意】**建筑能不能建**请一律以 <see cref="BuildingType.canBuild"/> 为准
        /// （统一入口：<see cref="BuildingType.CanBuildInteriorAt"/>），不要用本值自行推断 ——
        /// 模式对建筑的影响就是在 <c>ScenarioInit</c> / <c>ScenarioClear</c> 里改写 canBuild 实现的。
        /// </summary>
        public static int CurrentWorkingType { get; private set; } = 1;

        /// <summary>
        /// 是否处于工作制内政（<see cref="CurrentWorkingType"/> == 0）。
        /// </summary>
        public static bool IsWorkMode => CurrentWorkingType == 0;

        int mSelectedWorkingType = 1;

        /// <summary>
        /// 0是工作制 1是经典内政
        /// </summary>
        int selectedWorkingType
        {
            get { return mSelectedWorkingType; }
            set
            {
                mSelectedWorkingType = value;
                CurrentWorkingType = value;
            }
        }

        public override void Init()
        {
            Clear();

            // 增加剧本参数,用来修改内政类型, 工作模块启动的时候默认为当前类型,修改后才可以启动经典内政
            GameEvent.OnScenarioVariablesSetting += OnScenarioVariablesSetting;

            // 剧本初始化的时候启用设置好的内政类型
            GameEvent.OnScenarioInit += OnScenarioInit;
            GameEvent.OnScenarioEnd += OnScenarioEnd;
            GameEvent.OnInitBuildingMiniPanel += OnInitBuildingMiniPanel;
            GameEvent.OnGameSave += OnGameSave;
            GameEvent.OnCityCalculateHarvest += OnCityCalculateHarvest;

            GameEvent.OnGetJobCostAP += OnGetJobCostAP;

        }

        /// <summary>
        /// 保存自定义数据
        /// </summary>
        /// <param name="scenario"></param>
        /// <param name="index"></param>
        void OnGameSave(Scenario scenario, int index, bool isAuto)
        {
            scenario.Variables.SetExtensionData("WorkingType", selectedWorkingType);
        }

        public override void Clear()
        {
            GameEvent.OnScenarioVariablesSetting -= OnScenarioVariablesSetting;
            GameEvent.OnScenarioInit -= OnScenarioInit;
            GameEvent.OnScenarioEnd -= OnScenarioEnd;
            GameEvent.OnInitBuildingMiniPanel -= OnInitBuildingMiniPanel;
            GameEvent.OnGameSave -= OnGameSave;
            GameEvent.OnGetJobCostAP -= OnGetJobCostAP;
            GameEvent.OnCityCalculateHarvest -= OnCityCalculateHarvest;
        }

        void OnGetJobCostAP(JobType jobType, int cost, OverrideData<int> overrideData)
        {
            if (selectedWorkingType == 1)
                return;

            // 工作制下面这些政策不消耗AP
            switch ((CityJobType)jobType.Id)
            {
                case CityJobType.Inspection:
                case CityJobType.TrainTroops:
                case CityJobType.Searching:
                case CityJobType.RecruitTroops:
                case CityJobType.CreateItems:
                case CityJobType.CreateMachine:
                case CityJobType.CreateBoat:
                case CityJobType.CreateHorse:
                    overrideData.Set(1);
                    break;
            }
        }


        void OnScenarioInit(Scenario scenario)
        {
            if (scenario.Variables.HasExtensionData("WorkingType"))
                selectedWorkingType = scenario.Variables.GetExtensionData<int>("WorkingType");

            if (selectedWorkingType == 0)
            {
                GameSystem.GetSystem<ClassicsCityWorking>().ScenarioClear();
                ScenarioInit();

                customTitleName = "建筑工作";
                customTitleList = new List<ObjectSortTitle>[]
                {
                    new List<ObjectSortTitle>()
                    {
                        PersonSortFunction.SortByName,
                        PersonSortFunction.SortByCommand,
                        PersonSortFunction.SortByWork,
                        PersonSortFunction.SortByFeatureList,
                    },
                    new List<ObjectSortTitle>()
                    {
                        PersonSortFunction.SortByName,
                        PersonSortFunction.SortByStrength,
                        PersonSortFunction.SortByWork,
                        PersonSortFunction.SortByFeatureList,
                    },
                    new List<ObjectSortTitle>()
                    {
                        PersonSortFunction.SortByName,
                        PersonSortFunction.SortByIntelligence,
                        PersonSortFunction.SortByWork,
                        PersonSortFunction.SortByFeatureList,
                    },
                    new List<ObjectSortTitle>()
                    {
                        PersonSortFunction.SortByName,
                        PersonSortFunction.SortByPolitics,
                        PersonSortFunction.SortByWork,
                        PersonSortFunction.SortByFeatureList,
                    },
                    new List<ObjectSortTitle>()
                    {
                        PersonSortFunction.SortByName,
                        PersonSortFunction.SortByGlamour,
                        PersonSortFunction.SortByWork,
                        PersonSortFunction.SortByFeatureList,
                    },

                };
            }
            else
            {
                ScenarioClear();
            }
        }

        void OnScenarioEnd(Scenario scenario)
        {
            if (selectedWorkingType == 0)
            {
                ScenarioClear();
                GameSystem.GetSystem<ClassicsCityWorking>().ScenarioInit();
            }
        }

        void ScenarioInit()
        {
            GameEvent.OnBuildingContextMenuShow += OnBuildingContextMenuShow;
            GameEvent.OnBuildingTurnEnd += OnBuildingTurnEnd;
            GameEvent.OnCityMonthStart += OnCityMonthStart;
            GameEvent.OnCitySeasonStart += OnCitySeasonStart;
            GameEvent.OnCityTurnStart += OnCityTurnStart;
            GameEvent.OnCityTurnEnd += OnCityTurnEnd;
            GameEvent.OnCityContextMenuShow += OnCityContextMenuShow;
            GameEvent.OnCityAIPrepare += OnCityAIPrepare;

            // 【注意】符节台(41) ~ 炼兵所(46) 的可建标记**不在这里控制**。
            // 这几座在原版是 FacilityType_Government、限每城 1 座，与"工作制 / 经典内政"无关，
            // 因此它们的 canBuild 直接写在 `BuildingTypes.json` 里（均为 true）。
            // 早期版本在工作制 ScenarioInit 里开、ScenarioClear 里关，
            // 导致经典内政下被关掉、玩家永远看不到这几座建筑。
        }

        void ScenarioClear()
        {
            GameEvent.OnBuildingContextMenuShow -= OnBuildingContextMenuShow;
            GameEvent.OnBuildingTurnEnd -= OnBuildingTurnEnd;
            GameEvent.OnCityMonthStart -= OnCityMonthStart;
            GameEvent.OnCitySeasonStart -= OnCitySeasonStart;
            GameEvent.OnCityTurnStart -= OnCityTurnStart;
            GameEvent.OnCityTurnEnd -= OnCityTurnEnd;
            GameEvent.OnCityContextMenuShow -= OnCityContextMenuShow;
            GameEvent.OnCityAIPrepare -= OnCityAIPrepare;

            // 可建标记由 `BuildingTypes.json` 静态定义，清理由数据层负责，这里不再触碰
            // （详见 ScenarioInit 中的说明）。
        }

        /// <summary>
        /// 工作制下允许的城池 AI 命令集合。
        /// 工作制不产出治安 / 训练 / 募兵 / 兵装等独立命令(由建筑工作承担)。
        /// </summary>
        static readonly HashSet<string> workModeCommandIds = new HashSet<string>
        {
            "AIRewardPerson", "AIAttack", "AIReinforce", "AITradeFood", "AIIntrior",
             "AIMakeSupplyTroop", "AIResearch",
        };

        void OnCityAIPrepare(City city, Scenario scenario)
        {
            // 港关由 Port / Gate 自身处理,不走都市内政
            if (!city.IsCity())
                return;

            CityAI.CityBuildingTemplate = CityBuildingTemplate;
            List<System.Func<City, Scenario, bool>> AICommandList = city.AICommandList;

            // 【动态排序】按城池当前态势为命令评分并排序
            if (AIConfig.Instance.useDynamicCityOrder)
            {
                AICommandList.AddRange(CityAIOrderPlanner.Plan(city, scenario, workModeCommandIds));
                return;
            }

            // ===== 以下为回退用的硬编码顺序(useDynamicCityOrder = false 时生效) =====
            if (city.IsBorderCity)
            {
                AICommandList.Add(CityAI.AIRewardPerson);
                AICommandList.Add(CityAI.AIAttack);
                AICommandList.Add(CityAI.AIReinforce);
                AICommandList.Add(CityAI.AITradeFood);

                AICommandList.Add(CityAI.AIIntrior);
                AICommandList.Add(CityAI.AITradeFood);
            }
            else
            {
                AICommandList.Add(CityAI.AIRewardPerson);
                AICommandList.Add(CityAI.AITradeFood);
                // 物资输送已移交资源调度（ResourceDispatcher，势力级），这里不再挂城池运输命令
                AICommandList.Add(CityAI.AIIntrior);
                AICommandList.Add(CityAI.AIAttack);
                AICommandList.Add(CityAI.AIReinforce);

            }

            AICommandList.Add(CityAI.AICreateMachine);
            AICommandList.Add(CityAI.AICreateBoat);
            AICommandList.Add(CityAI.AIMakeSupplyTroop);
        }

        void OnInitBuildingMiniPanel(Building building, List<ObjectSortTitle> objectSortTitles)
        {
            for (int i = 0; i < building.BuildingType.workerLimit; i++)
            {
                objectSortTitles.Add(BuildingSortFunction.GetSortByWorkSlot(i).SetAlignment((int)TextAnchor.MiddleCenter));
            }
        }

        void OnScenarioVariablesSetting(IVariablesSetting variablesSetting, Scenario scenario)
        {
            //selectedWorkingType = 1;
            variablesSetting.AddDropdownItem(GameLanguage.GetString(10000010), selectedWorkingType,
                new List<string>(new string[]
                {
                    GameLanguage.GetString(10000009),
                    GameLanguage.GetString(10000008)
                }),
                (index) =>
                {
                    selectedWorkingType = index;
                });
        }

        void OnCityContextMenuShow(IContextMenuData menuData, City city)
        {
            TargetCity = city;
            if (city.IsCity() && city.BelongForce != null && city.BelongForce.IsPlayer && city.BelongForce == Scenario.Cur.CurRunForce)
            {
                bool b = city.GetExtensionData<bool>("AppointWorking");
                // 排序值就是框架自己的值，Add 的同时登记进 CityMenuOrder 供 MOD 查询；
                // 委任按钮的标题是本地化字符串（当不了路径），故用固定 key 登记
                const int autoWorkingOrder = 99999;
                CityMenuOrder.Record(CityMenuOrder.AutoAppointWorkingKey, autoWorkingOrder);
                menuData.Add(GameLanguage.GetString(b ? 10000004 : 10000003), autoWorkingOrder, city, OnClickMenuItem_CityAutoWorking, true);

                CityMenuOrder.Add(menuData, "自动设置", 99998, city, OnClickMenuItem_AutoSetWorking, true);
            }
        }

        void OnClickMenuItem_AutoSetWorking(IContextMenuItem contextMenuItem)
        {
            AppointWorking(TargetCity, Scenario.Cur);
            // 【性能】原 ForEach(lambda) 捕获 TargetCity，改为按下标遍历。
            for (int i = 0; i < TargetCity.allBuildings.Count; i++)
            {
                Building building = TargetCity.allBuildings[i];
                if (building != null && building.isComplate)
                    building.Render?.UpdateRender();
            }
        }

        void OnClickMenuItem_CityAutoWorking(IContextMenuItem contextMenuItem)
        {
            bool b = !TargetCity.GetExtensionData<bool>("AppointWorking");
            TargetCity.SetExtensionData<bool>("AppointWorking", b);
            if (b)
            {
                string[] ts = GameLanguage.GetString(10000004).Split("/");
                contextMenuItem.SetTitle(ts[ts.Length - 1]);
                AppointWorking(TargetCity, Scenario.Cur);
            }
            else
            {
                string[] ts = GameLanguage.GetString(10000003).Split("/");
                contextMenuItem.SetTitle(ts[ts.Length - 1]);
            }
        }


        protected virtual void OnBuildingContextMenuShow(IContextMenuData menuData, BuildingBase building)
        {
            if (building.BelongCity != null && building.BelongForce != null && building.BelongForce.IsPlayer && building.BelongForce == Scenario.Cur.CurRunForce)
            {
                TargetBuilding = building as Building;

                // 工作设置
                menuData.Add(GameLanguage.GetString(10000001), 10, null, OnClickMenuItem_WorkerSet, true);

                // 工作(自动)
                menuData.Add(GameLanguage.GetString(10000002), 11, null, OnClickMenuItem_AutoWorkerSet, true);

                // 清理
                menuData.Add(GameLanguage.GetString(10000005), 12, null, OnClickMenuItem_ClearWorkerSet, true);
            }
        }

        protected virtual void OnClickMenuItem_WorkerSet(IContextMenuItem contextMenuItem)
        {
            // 工作设置
            Enter();
        }

        protected virtual void OnClickMenuItem_ClearWorkerSet(IContextMenuItem contextMenuItem)
        {
            // 工作设置
            City belongCity = TargetBuilding.BelongCity;
            if (belongCity == null) return;

            if (TargetBuilding.Workers != null)
            {
                // 【性能】原 ForEach(lambda) 改为按下标遍历。
                // SangoObjectList.ForEach 本身是倒序，这里保持倒序以免后续维护时误判顺序。
                for (int i = TargetBuilding.Workers.Count - 1; i >= 0; i--)
                {
                    Person person = TargetBuilding.Workers[i];
                    if (person != null)
                        person.workingBuilding = null;
                }
                TargetBuilding.Workers.Clear();
            }

            TargetBuilding.Render.UpdateRender();
        }

        protected virtual void OnClickMenuItem_AutoWorkerSet(IContextMenuItem contextMenuItem)
        {
            // 自动设置
            City belongCity = TargetBuilding.BelongCity;
            if (belongCity == null) return;

            BuildingType targetBuildingType = TargetBuilding.BuildingType;

            if (TargetBuilding.Workers != null)
            {
                // 【性能】原 ForEach(lambda) 改为按下标遍历。
                // SangoObjectList.ForEach 本身是倒序，这里保持倒序以免后续维护时误判顺序。
                for (int i = TargetBuilding.Workers.Count - 1; i >= 0; i--)
                {
                    Person person = TargetBuilding.Workers[i];
                    if (person != null)
                        person.workingBuilding = null;
                }
                TargetBuilding.Workers.Clear();
            }

            List<Person> persons = new List<Person>();
            for (int i = 0; i < belongCity.FreePersonCount; i++)
            {
                Person person = belongCity.freePersons[i];
                if (person == null) continue;
                if (person.workingBuilding != null)
                    continue;
                persons.Add(person);
            }

            if (persons.Count > 0)
            {
                persons.Sort((a, b) => -a.GetAttribute(targetBuildingType.effectAttrType).CompareTo(b.GetAttribute(targetBuildingType.effectAttrType)));
                if (TargetBuilding.Workers == null)
                {
                    TargetBuilding.Workers = new SangoObjectList<Person>();
                }
            }

            for (int i = 0; i < persons.Count; i++)
            {
                if (i < targetBuildingType.workerLimit)
                {
                    Person person = persons[i];
                    TargetBuilding.Workers.Add(person);
                    person.workingBuilding = TargetBuilding;
                }
            }
            TargetBuilding.Render.UpdateRender();

        }

        public void AutoSetWorker(Building target)
        {
            City belongCity = target.BelongCity;
            if (belongCity == null) return;

            BuildingType targetBuildingType = target.BuildingType;

            if (target.Workers != null)
            {
                // 【性能】原 ForEach(lambda) 改为按下标遍历（保持 SangoObjectList 的倒序语义）。
                for (int wi = target.Workers.Count - 1; wi >= 0; wi--)
                {
                    Person person = target.Workers[wi];
                    if (person != null)
                        person.workingBuilding = null;
                }
                target.Workers.Clear();
            }

            List<Person> persons = new List<Person>();
            for (int i = 0; i < belongCity.FreePersonCount; i++)
            {
                Person person = belongCity.freePersons[i];
                if (person == null) continue;
                if (person.workingBuilding != null)
                    continue;
                persons.Add(person);
            }

            if (persons.Count > 0)
            {
                persons.Sort((a, b) => -a.GetAttribute(targetBuildingType.effectAttrType).CompareTo(b.GetAttribute(targetBuildingType.effectAttrType)));
                if (target.Workers == null)
                {
                    target.Workers = new SangoObjectList<Person>();
                }
            }

            for (int i = 0; i < persons.Count; i++)
            {
                if (i < targetBuildingType.workerLimit)
                {
                    Person person = persons[i];
                    target.Workers.Add(person);
                    person.workingBuilding = target;
                }
            }
        }

        void AutoSetWorker(City city, List<PBuilding> pBuildings)
        {
            City belongCity = city;
            if (belongCity == null) return;

            for (int i = 0; i < pBuildings.Count; i++)
            {
                Building target = pBuildings[i].building;
                if (target.Workers != null)
                {
                    // 【性能】原 ForEach(lambda) 改为按下标遍历（保持 SangoObjectList 的倒序语义）。
                    for (int wi = target.Workers.Count - 1; wi >= 0; wi--)
                    {
                        Person person = target.Workers[wi];
                        if (person != null)
                            person.workingBuilding = null;
                    }
                    target.Workers.Clear();
                }
            }

            List<Person> persons = new List<Person>();
            for (int i = 0; i < belongCity.FreePersonCount; i++)
            {
                Person person = belongCity.freePersons[i];
                if (person == null) continue;
                if (person.workingBuilding != null)
                    continue;
                persons.Add(person);
            }

            for (int j = 0; j < 3; j++)
            {
                for (int i = 0; i < pBuildings.Count; i++)
                {
                    Building target = pBuildings[i].building;
                    BuildingType targetBuildingType = target.BuildingType;
                    if (target.Workers == null)
                        target.Workers = new SangoObjectList<Person>();
                    if (persons.Count > 0 && target.Workers.Count < targetBuildingType.workerLimit)
                    {
                        switch (targetBuildingType.kind)
                        {
                            case (int)BuildingKindType.Barracks:
                                // 轻视士兵,70%概率不考虑此行动
                                if (city.BelongCorps.GetAppointValue(Corps.AppointContentType.Store_Troops) == 1)
                                {
                                    if (city.BelongCorps.GetAppointValue(Corps.AppointContentType.ConserveGold) == 1)
                                    {
                                        if (GameRandom.Chance(80))
                                            continue;
                                    }
                                    else
                                    {
                                        if (GameRandom.Chance(60))
                                            continue;
                                    }
                                }
                                break;
                            case (int)BuildingKindType.BlacksmithShop:
                                {
                                    // 枪 / 戟 / 弩三种兵装**全部**轻视才不给锻冶厂派工 —— 这里是"要不要派人上工"的
                                    // 提前退出，与 :1490 附近按种类分别把生产等级置 0 的做法并不冲突。
                                    // 注意不要和 BuildingPlanner.CheckPlayerCorpsSetting 的 `||` 搞混：
                                    // 那边判的是"要不要建锻冶厂"，原版 dev_ai.cpp:719-721 用的就是 `or`
                                    // （任一未勾选 → 锻冶厂上限置 0），两者口径不同是**有意**的。
                                    if (city.BelongCorps.GetAppointValue(Corps.AppointContentType.MakeItem_Crossbow) == 1
                                         && city.BelongCorps.GetAppointValue(Corps.AppointContentType.MakeItem_Halberd) == 1
                                          && city.BelongCorps.GetAppointValue(Corps.AppointContentType.MakeItem_Spear) == 1
                                        )
                                    {
                                        continue;
                                    }
                                }
                                break;
                            case (int)BuildingKindType.Stable:
                                if (city.BelongCorps.GetAppointValue(Corps.AppointContentType.MakeItem_Horse) == 1)
                                {
                                    continue;
                                }
                                break;
                            case (int)BuildingKindType.BoatFactory:
                                {
                                    if (city.BelongCorps.GetAppointValue(Corps.AppointContentType.MakeItem_Boat) == 1)
                                    {
                                        continue;
                                    }
                                }
                                break;
                            case (int)BuildingKindType.MechineFactory:
                                {
                                    if (city.BelongCorps.GetAppointValue(Corps.AppointContentType.MakeItem_Machine) == 1)
                                    {
                                        continue;
                                    }
                                }
                                break;
                        }

                        persons.Sort((a, b) => -a.GetAttribute(targetBuildingType.effectAttrType).CompareTo(b.GetAttribute(targetBuildingType.effectAttrType)));

                        Person person = persons[0];
                        target.Workers.Add(person);
                        persons.RemoveAt(0);
                        person.workingBuilding = target;
                    }
                }
            }
        }

        public int GetCityLeaderInfuse(City city, int effectAttrType)
        {
            Person leader = city.Leader;
            int leaderAttrValue = 0;
            if (leader != null)
                leaderAttrValue = leader.GetAttribute(effectAttrType);
            // 计算公式
            return 100 + (int)((Mathf.Pow(Mathf.Max(40, leaderAttrValue), 1.5f) / 10 - 25) / 3f);
        }

        public int GetPersonInfuse(Person[] workers, int effectAttrType)
        {
            int person_factor = 100;
            if (workers == null) return person_factor;
            for (int i = 0; i < workers.Length; i++)
            {
                Person person = workers[i];
                if (person != null)
                {
                    person_factor += (int)(Mathf.Pow(Mathf.Max(40, person.GetAttribute(effectAttrType)), 0.5f) * 100 / (8 * (i + 1)));
                }
            }
            return person_factor;
        }

        List<Person> worker_list = new List<Person>();
        /// <summary>
        /// 在回合末计算产出
        /// </summary>
        /// <param name="building"></param>
        /// <param name="scenario"></param>
        void OnBuildingTurnEnd(Building building, Scenario scenario)
        {
            if (!building.IsIntorBuilding())
                return;

            City belongCity = building.BelongCity;
            if (belongCity == null) return;
            if (!building.isComplate) return;
            BuildingType buildingType = building.BuildingType;

            // 计算太守对于收入的影响
            int leader_factor = GetCityLeaderInfuse(belongCity, buildingType.effectAttrType);
            bool hasWorker = false;
            worker_list.Clear();
            if (building.Workers != null)
            {
                for (int i = 0; i < buildingType.workerLimit; i++)
                {
                    Person person = null;
                    if (i < building.Workers.Count)
                        person = building.Workers.Get(i);
                    if (person != null && person.IsFree && !person.ActionOver)
                    {
                        worker_list.Add(person);
                        hasWorker = true;
                    }
                }
            }
            Person[] personArray = worker_list.ToArray();
            ScenarioVariables variables = scenario.Variables;
            City city = building.BelongCity;
            int person_factor = GetPersonInfuse(personArray, buildingType.effectAttrType);
            float securityInfluence = (((float)city.security / variables.securityInfluenceMax) - 1) * variables.securityInfluence;
            // 【已移除民心项】民心只服务于旧人口模型，旧系统删除后它不再影响建筑收益
            float leftInfluence = 1.0f + securityInfluence;

            float totalFoodFactor = (city.IsPlayer ? variables.playerFoodFactor : variables.foodFactor);
            float totalGoldFactor = (city.IsPlayer ? variables.playerGoldFactor : variables.goldFactor);

            int totalFactor = leader_factor * person_factor;
            int jobId = buildingType.jobId;
            JobType jobType = Scenario.Cur.CommonData.JobTypes.Get(jobId);
            GameUtility.InitJobFeature(building.Workers, belongCity, building);
            Tools.OverrideData<int> overrideData = Tools.OverrideData<int>.Create(0);

            // 建筑累积收益
            if (buildingType.foodGain > 0)
            {
                int value = (int)((buildingType.foodGain / classiceGainFactor * totalFactor / 10000) * leftInfluence * (totalFoodFactor + city.extraGainFoodFactor));
                overrideData.Value = value;
                GameEvent.OnBuildingCalculateFoodGain?.Invoke(building, overrideData);
                building.AccumulatedFood += HantuPopulation.FarmFood(building, overrideData.Value);
            }

            if (buildingType.goldGain > 0)
            {
                int value = (int)((buildingType.goldGain / classiceGainFactor * totalFactor / 10000) * leftInfluence * (totalGoldFactor + city.extraGainGoldFactor));
                overrideData.Value = value;
                GameEvent.OnBuildingCalculateGoldGain?.Invoke(building, overrideData);
                building.AccumulatedGold += HantuPopulation.MarketGold(building, overrideData.Value);
            }

            if (buildingType.populationGain > 0)
            {
                int value = buildingType.populationGain / classiceGainFactor * totalFactor / 10000;
                overrideData.Value = value;
                GameEvent.OnBuildingCalculatePopulationGain?.Invoke(building, overrideData);
                building.AccumulatedPopulation += overrideData.Value;
            }

            int productCost = buildingType.productCost;
            // 走 JobType 的统一入口，让 OnGetJobTPGain 也能改写"设施内工作"的技巧点
            int techniquePointGain = JobType.GetJobTPGain(jobId);
            int meritGain = jobType.meritGain;
            if (hasWorker)
            {
                // 计算工作消耗
                overrideData.Value = productCost;
                GameEvent.OnCityCheckJobCost?.Invoke(belongCity, jobId, personArray, overrideData);
                productCost = overrideData.Value;

                // 计算技巧值获取
                overrideData.Value = techniquePointGain;
                GameEvent.OnCityJobGainTechniquePoint?.Invoke(belongCity, jobId, personArray, overrideData);
                techniquePointGain = overrideData.Value;

                // 计算经验(功绩)获取
                overrideData.Value = meritGain;
                GameEvent.OnCityJobGainMerit?.Invoke(belongCity, jobId, personArray, overrideData);
                meritGain = overrideData.Value;

                // 经验获取
                for (int i = 0; i < personArray.Length; i++)
                {
                    Person person = personArray[i];
                    if (person == null) continue;
                    person.merit += meritGain;
                    person.GainExp(meritGain);
                    person.GainJobAttributeExp(jobId);      // 内政工作 → 对应属性经验
                    //person.ActionOver = true;
                }

                belongCity.BelongForce.GainTechniquePoint(techniquePointGain);
            }

            if (buildingType.product > 0)
            {
                if (hasWorker && belongCity.gold > productCost)
                {
                    // 计算建筑实际产出
                    int product = buildingType.product;
                    overrideData.Value = product;
                    GameEvent.OnBuildingCalculateProduct?.Invoke(building, overrideData);
                    product = overrideData.Value;

                    // 计算单独产出逻辑
                    switch (buildingType.kind)
                    {
                        case (int)BuildingKindType.Barracks:
                            {
                                int value = product * totalFactor / 10000;
                                overrideData.Value = value;
                                GameEvent.OnCityJobResult?.Invoke(belongCity, jobId, personArray, overrideData);

                                // 治安对征兵的影响
                                overrideData.Value = (int)(overrideData.Value * (1f - Mathf.Max(0, (100 - belongCity.security)) * scenario.Variables.securityInfluenceRecruitTroops));

                                // 额外降低治安
                                int s = -GameRandom.Range(1, 3);
                                belongCity.AddSecurity(s);
                                building.Render?.ShowInfo(s, (int)InfoType.Security);
                                long projectedTroops = (long)belongCity.troops + overrideData.Value;
                                if (!variables.hantuPopulationEnabled && projectedTroops > 0)
                                {
                                    belongCity.morale = (int)(((long)belongCity.troops * belongCity.morale + (long)overrideData.Value * 30) / projectedTroops);
                                }
                                building.AccumulatedProduct += overrideData.Value;

                            }
                            break;
                        default:
                            {
                                int value = product * totalFactor / 10000;
                                overrideData.Value = value;

                                GameEvent.OnCityJobResult?.Invoke(belongCity, jobId, personArray, overrideData);
                                building.AccumulatedProduct += overrideData.Value;
                            }
                            break;
                    }

                    if (productCost > 0)
                    {
                        belongCity.gold -= buildingType.productCost;
                        building.Render?.ShowInfo(-buildingType.productCost, (int)InfoType.Gold);
                    }
                }
                else
                {
                    // 闲置产出
                    int value = buildingType.emptyProduct * leader_factor / 100;
                    overrideData.Value = value;

                    GameEvent.OnBuildingCalculateProduct?.Invoke(building, overrideData);
                    building.AccumulatedProduct += overrideData.Value;
                }
            }
            overrideData.Recycle();
            GameUtility.ClearJobFeature();
        }

        /// <summary>
        /// 生产物品入库前，按 OnBuildingProduceItem 修正数量（建筑特色：提升某类兵装产量）。
        /// </summary>
        /// <param name="building">生产建筑</param>
        /// <param name="storeKind">物品存储类别</param>
        /// <param name="count">原始产出数量</param>
        /// <returns>修正后的数量</returns>
        int ApplyProduceItemCount(Building building, int storeKind, int count)
        {
            if (GameEvent.OnBuildingProduceItem == null)
                return count;
            Tools.OverrideData<int> data = Tools.OverrideData<int>.Create(count);
            GameEvent.OnBuildingProduceItem.Invoke(building, storeKind, data);
            return data.ValueAndRecycle;
        }

        void OnCityCalculateHarvest(City city)
        {
            if (city.BelongCorps == null)
                return;

            ScenarioVariables variables = Scenario.Cur.Variables;

            // 计算太守对于收入的影响
            int leader_factor = GetCityLeaderInfuse(city, (int)AttributeType.Politics);
            int totalFoodValue = 0;// city.BaseGainFood * leader_factor / 100;
            int totalGoldValue = 0;// city.BaseGainGold * leader_factor / 100;
            Tools.OverrideData<int> overrideData = Tools.OverrideData<int>.Create(0);

            float securityInfluence = (((float)city.security / variables.securityInfluenceMax) - 1) * variables.securityInfluence;
            // 【已移除民心项】同 OnCityCalculateIncome：民心只服务于旧人口模型
            float leftInfluence = 1.0f + securityInfluence;

            float totalFoodFactor = (city.IsPlayer ? variables.playerFoodFactor : variables.foodFactor);
            float totalGoldFactor = (city.IsPlayer ? variables.playerGoldFactor : variables.goldFactor);

            // 计算建筑收入
            // 【性能】原 ForEach(lambda) 捕获 city / worker_list / leader_factor / overrideData /
            // totalFoodValue / totalGoldValue，改为按下标遍历。
            // 外层用 bi 而不是 i：内层已有 for (int i = 0; i < buildingType.workerLimit; i++)。
            for (int bi = 0; bi < city.allBuildings.Count; bi++)
            {
                Building x = city.allBuildings[bi];
                if (x == null)
                    continue;
                if (x.isComplate && x.IsIntorBuilding())
                {
                    BuildingType buildingType = x.BuildingType;
                    if (buildingType.foodGain > 0 || buildingType.goldGain > 0)
                    {
                        worker_list.Clear();
                        if (x.Workers != null)
                        {
                            for (int i = 0; i < buildingType.workerLimit; i++)
                            {
                                Person person = null;
                                if (i < x.Workers.Count)
                                    person = x.Workers.Get(i);
                                if (person != null && person.IsFree && !person.ActionOver)
                                {
                                    worker_list.Add(person);
                                }
                            }
                        }
                        Person[] personArray = worker_list.ToArray();
                        int person_factor = GetPersonInfuse(personArray, buildingType.effectAttrType);
                        int totalFactor = leader_factor * person_factor;
                        GameUtility.InitJobFeature(x.Workers, city, x);

                        if (buildingType.foodGain > 0)
                        {
                            int value = (int)((buildingType.foodGain / classiceGainFactor * totalFactor / 10000) * leftInfluence * (totalFoodFactor + city.extraGainFoodFactor));
                            overrideData.Value = value;
                            GameEvent.OnBuildingCalculateFoodGain?.Invoke(x, overrideData);
                            totalFoodValue += HantuPopulation.FarmFood(x, overrideData.Value);
                        }

                        if (buildingType.goldGain > 0)
                        {
                            int value = (int)((buildingType.goldGain / classiceGainFactor * totalFactor / 10000) * leftInfluence * (totalGoldFactor + city.extraGainGoldFactor));
                            overrideData.Value = value;
                            GameEvent.OnBuildingCalculateGoldGain?.Invoke(x, overrideData);
                            totalGoldValue += HantuPopulation.MarketGold(x, overrideData.Value);
                        }

                        GameUtility.ClearJobFeature();
                    }
                }
            }

            city.totalGainFood = totalFoodValue * 9 + city.BaseGainFood * leader_factor / 100 + HantuPopulation.FoodTax(city);
            overrideData.Value = city.totalGainFood;
            GameEvent.OnCityCalculateFoodHarvest?.Invoke(city, overrideData);
            GameEvent.OnCityCalculateFoodHarvestAfter?.Invoke(city, overrideData);
            city.totalGainFood = overrideData.Value;

            city.totalGainGold = totalGoldValue * 3 + city.BaseGainGold * leader_factor / 100 + HantuPopulation.GoldTax(city);
            overrideData.Value = city.totalGainGold;
            GameEvent.OnCityCalculateGoldHarvest?.Invoke(city, overrideData);
            GameEvent.OnCityCalculateGoldHarvestAfter?.Invoke(city, overrideData);
            city.totalGainGold = overrideData.Value;
        }

        /// <summary>
        /// 季度收入粮食
        /// </summary>
        /// <param name="scenario"></param>
        /// <returns></returns>
        public void OnCitySeasonStart(City city, Scenario scenario)
        {
            if (city.BelongCorps == null)
                return;

            // 计算太守对于收入的影响
            int leader_factor = GetCityLeaderInfuse(city, (int)AttributeType.Politics);
            int totalValue = city.BaseGainFood * leader_factor / 100;
            // 【性能】原 ForEach(lambda) 捕获 totalValue，改为按下标遍历（每城每月结算路径）。
            for (int i = 0; i < city.allBuildings.Count; i++)
            {
                Building building = city.allBuildings[i];
                if (building == null)
                    continue;
                totalValue += building.AccumulatedFood;
                building.AccumulatedFood = 0;
            }

            // 【人口税粮】旧"人口 × 系数"的粮食加成随旧人口系统删除；
            // 新系统统一走 HantuPopulation.FoodTax（与 Hantu 关闭时返回 0 一致）
            totalValue += HantuPopulation.FoodTax(city);

            Tools.OverrideData<int> overrideData = Tools.OverrideData<int>.Create(totalValue);
            GameEvent.OnCityGainFoodHarvest?.Invoke(city, overrideData);
            city.AddFood(overrideData.Value);
            //totalValue = GameRandom.Random(totalValue, 0.05f);
            Sango.Log.Info($"城市：{city.Name}, 收获粮食：{totalValue}, 现有粮食: {city.food}");
            city.Render?.ShowInfo(totalValue, (int)InfoType.Food);
        }

        /// <summary>
        /// 月度金钱收入
        /// </summary>
        /// <param name="scenario"></param>
        /// <returns></returns>
        public void OnCityMonthStart(City city, Scenario scenario)
        {
            if (city.BelongCorps == null)
                return;

            // 计算太守对于收入的影响
            int leader_factor = GetCityLeaderInfuse(city, (int)AttributeType.Politics);
            int totalValue = city.BaseGainGold * leader_factor / 100;
            //Sango.Log.Error($"太守P:{leader_factor}, city.BaseGainGold{city.BaseGainGold}, t:{totalValue}");
            // 【性能】原 ForEach(lambda) 捕获 totalValue，改为按下标遍历（每城每月结算路径）。
            for (int i = 0; i < city.allBuildings.Count; i++)
            {
                Building building = city.allBuildings[i];
                if (building == null)
                    continue;
                if (building.AccumulatedGold > 0)
                {
                    totalValue += building.AccumulatedGold;
                    //Sango.Log.Error($"建筑:{building.Name}, AccumulatedGold{building.AccumulatedGold}, t:{totalValue}");
                    building.AccumulatedGold = 0;
                }
            }

            // 【人口税金】旧"人口 × 系数"的金收入随旧人口系统删除；
            // 新系统统一走 HantuPopulation.GoldTax（Hantu 关闭时返回 0）
            totalValue += HantuPopulation.GoldTax(city);

            Tools.OverrideData<int> overrideData = Tools.OverrideData<int>.Create(totalValue);
            GameEvent.OnCityGainGoldHarvest?.Invoke(city, overrideData);
            city.AddGold(overrideData.Value);

            //Sango.Log.Error($"all: t:{totalValue}");
            //totalFoodt = GameRandom.Random(totalFood, 0.05f);

            Sango.Log.Info($"城市：{city.Name},  收获资金：{totalValue}, 现有资金: {city.gold}");
            city.Render?.ShowInfo(overrideData.Value, (int)InfoType.Gold);

        }

        struct PBuilding
        {
            public float p;
            public Building building;
        }


        /// <summary>
        /// 委任工作
        /// </summary>
        /// <param name="scenario"></param>
        public void AppointWorking(City city, Scenario scenario)
        {
            /*
                治安预留1人, 训练看气力, 征兵看粮食收入, 生产看兵器缺口
             */
            // 【空 switch 移除】这里原计划按城市委任方针（重视内政 / 重视军事 / 均衡发展）
            // 分支配置人手，但分支从未实现 —— 空的 switch 会报 CS1522。
            // 目前行为等价于"忽略 workingAppointType"，下方按设施容量统一分配。

            // 【性能】两条 ForEach(lambda) 改为按下标遍历。
                            for (int bi = 0; bi < city.allBuildings.Count; bi++)
                            {
                                Building building = city.allBuildings[bi];
                                if (building != null && building.isComplate)
                                    building.Workers?.Clear();
                            }
                            for (int pi = 0; pi < city.allPersons.Count; pi++)
                            {
                                Person person = city.allPersons[pi];
                                if (person != null)
                                    person.workingBuilding = null;
                            }

            float targetGold = 3000f;
            if (city.BelongCorps.GetAppointValue(Corps.AppointContentType.ConserveGold) == 1)
                targetGold *= 2;

            float targetFood = city.troops * 2.5f;
            if (city.BelongCorps.GetAppointValue(Corps.AppointContentType.Store_Food) == 1)
                targetFood = Math.Min(targetFood, 50000);

            float targetTroop = city.food / 2f;
            if (city.BelongCorps.GetAppointValue(Corps.AppointContentType.Store_Troops) == 1)
                targetTroop = Math.Min(targetTroop, 20000); ;

            float targetItemNumber = city.troops * 1.2f;
            float targetHorseNumber = city.troops;
            float targetBoatNumber = 100f;
            float targetMachineNumber = 100f;
            float targetSecurity = 90;
            float targetMorale = 100;
            if (city.IsBorderCity)
            {
                targetMorale = city.MaxMorale;
                targetGold = 500;
            }

            float goldP = city.gold / targetGold;
            float foodP = city.food / targetFood;
            float troopP = city.troops / targetTroop;
            int totalWeaponNum = city.itemStore.GetNumber(new int[] { 2, 3, 4 });
            float itemP = totalWeaponNum / targetItemNumber;
            int totalHorseNum = city.itemStore.GetNumber((int)ItemStoreKindType.Horse);
            float horseP = totalHorseNum / targetHorseNumber;
            int totalBoatNum = city.itemStore.GetNumber((int)ItemStoreKindType.Boat);
            float boatP = totalBoatNum / targetBoatNumber;
            int totalMachineNum = city.itemStore.GetNumber(new int[] { (int)ItemStoreKindType.Helepolis, (int)ItemStoreKindType.Catapult });
            float machineP = totalMachineNum / targetMachineNumber;
            float securityP = Math.Max(0, city.security - 50) / (targetSecurity - 50);
            float moraleP = city.morale / targetMorale;
            float recruitP = (city.invisiblePersons.Count > 0 || city.wildPersons.Count > 0 || city.captiveList.Count > 0) ? 0 : 1;
            List<PBuilding> pBuildings = new List<PBuilding>();
            // 【性能】原 ForEach(lambda) 捕获十余个局部变量，改为按下标遍历
            //（外层用 bi，避开内部的 for (int itemTypeId…) 与 itemTypeId 循环）。
            for (int bi = 0; bi < city.allBuildings.Count; bi++)
            {
                Building building = city.allBuildings[bi];
                if (building == null || !building.isComplate)
                    continue;

                BuildingType buildingType = building.BuildingType;
                switch (buildingType.kind)
                {
                    case (int)BuildingKindType.Farm:
                    case (int)BuildingKindType.Barn:
                    case (int)BuildingKindType.MilitaryGarrison:
                        pBuildings.Add(new PBuilding() { p = foodP, building = building });
                        break;
                    case (int)BuildingKindType.Market:
                    case (int)BuildingKindType.FishMarket:
                    case (int)BuildingKindType.BigMarket:
                    case (int)BuildingKindType.BlackMarket:
                    case (int)BuildingKindType.Mint:
                        pBuildings.Add(new PBuilding() { p = goldP, building = building });
                        break;
                    case (int)BuildingKindType.Barracks:
                        if (troopP < 1 && (!scenario.Variables.hantuPopulationEnabled || HantuPopulation.RecruitLimit(city) > 0))
                            pBuildings.Add(new PBuilding() { p = troopP, building = building });
                        break;
                    case (int)BuildingKindType.BlacksmithShop:
                        {
                            if (goldP > 1 || itemP < 1)
                            {
                                pBuildings.Add(new PBuilding() { p = itemP, building = building });
                                // 设置产出
                                // 统计适应偏向
                                int[] levelTotal = new int[3] { 1, 1, 1 };
                                // 【性能】原 ForEach(lambda) 捕获 levelTotal，改为按下标遍历（2 处同模式）。
                                for (int pi = 0; pi < city.allPersons.Count; pi++)
                                {
                                    Person x = city.allPersons[pi];
                                    if (x == null) continue;
                                    levelTotal[0] += x.SpearLv;
                                    levelTotal[1] += x.HalberdLv;
                                    levelTotal[2] += x.CrossbowLv;
                                }

                                int sumTotal = levelTotal[0] + levelTotal[1] + levelTotal[2];

                                for (int itemTypeId = 2; itemTypeId <= 4; itemTypeId++)
                                {
                                    int itemNum = city.itemStore.GetNumber(itemTypeId);
                                    int destNum = totalWeaponNum * levelTotal[itemTypeId - 2] / sumTotal;
                                    levelTotal[itemTypeId - 2] = Mathf.Max(1, (destNum - itemNum) / 100);
                                }

                                int targetIndex = GameRandom.RandomWeightIndex(levelTotal);
                                building.ProductItemId = targetIndex + 2;

                            }
                        }
                        break;
                    case (int)BuildingKindType.Stable:
                        if (goldP > 1 || horseP < 1)
                            pBuildings.Add(new PBuilding() { p = horseP, building = building });
                        break;
                    case (int)BuildingKindType.BoatFactory:
                        {
                            if (goldP > 1 || boatP < 1)
                            {
                                pBuildings.Add(new PBuilding() { p = boatP, building = building });
                                int targetBoatId = 12;
                                ItemType itemType = scenario.GetObject<ItemType>(targetBoatId);
                                if (itemType.IsValid(city.BelongForce))
                                {
                                    building.ProductItemId = targetBoatId;
                                }
                                else
                                {
                                    building.ProductItemId = targetBoatId - 1;
                                }
                            }
                        }
                        break;
                    case (int)BuildingKindType.MechineFactory:
                        {
                            if (goldP > 1 || machineP < 1)
                            {
                                pBuildings.Add(new PBuilding() { p = machineP, building = building });
                                int monsterNum = city.itemStore.GetNumber((int)ItemStoreKindType.Helepolis);
                                int towerNum = city.itemStore.GetNumber((int)ItemStoreKindType.Catapult);

                                int tagetItemId;
                                int totalNum;
                                ItemType targetItemType;
                                if (towerNum > monsterNum)
                                {
                                    tagetItemId = 7;
                                    totalNum = monsterNum;
                                    targetItemType = scenario.GetObject<ItemType>(tagetItemId);
                                    if (!targetItemType.IsValid(city.BelongForce))
                                        tagetItemId--;
                                }
                                else
                                {
                                    tagetItemId = 9;
                                    totalNum = towerNum;
                                    targetItemType = scenario.GetObject<ItemType>(tagetItemId);
                                    if (!targetItemType.IsValid(city.BelongForce))
                                        tagetItemId--;
                                }
                                building.ProductItemId = tagetItemId;
                            }
                        }
                        break;
                    case (int)BuildingKindType.MilitaryOffice:
                        if (securityP < 1 || moraleP < 1)
                        {
                            pBuildings.Add(new PBuilding() { p = Math.Min(securityP, moraleP), building = building });
                        }
                        break;
                    case (int)BuildingKindType.RecruitBuilding:
                        pBuildings.Add(new PBuilding() { p = recruitP, building = building });
                        break; ;
                }
            }

            pBuildings.Sort((a, b) => a.p.CompareTo(b.p));

            AutoSetWorker(city, pBuildings);
        }

        /// <summary>
        /// 人才府自动登用的候选快照（本城 + 下属港关的在野武将）。
        /// 复用同一实例，避免每回合每城都 new List。
        /// </summary>
        static List<Person> sAutoRecruitCandidates = new List<Person>();

        /// <summary>
        /// 人才府自动登用的执行武将快照（已排除人材府自己的工人）。
        /// 复用同一实例，避免每回合每城都 new List。
        /// </summary>
        static List<Person> sAutoRecruitExecutors = new List<Person>();

        /// <summary>
        /// 人材府自动登用（每回合一次）。
        ///
        /// 【口径】与城池 AI 的登用（CityAI.AIRecruitPerson）共用 City.CollectWildPersons，
        /// 保证"搜索在港关发现的人才"两边都能登到。
        ///
        /// 【必须过滤的三类目标】旧实现把在野名册原样交给军师推荐，不做任何筛选：
        ///   · 被本势力禁仕官的人（半年内拒绝过我方）—— 掷骰可能"成功"，
        ///     但 Person.BeRecruit 的禁仕官闸门会拒绝，人继续留在野，
        ///     下一回合又被推荐 → 玩家看到的"一会成功一会失败、人一直在野"就是这条；
        ///   · 在职君主 / 特殊武将（异族 / 贼 / 事件）—— 本来就不是登用对象；
        ///   · 已被我方派出登用的目标 —— 避免同一目标叠多个出使任务。
        /// </summary>
        /// <param name="city">人材府所在城</param>
        /// <param name="building">人材府建筑</param>
        void AutoRecruitFromBuilding(City city, Building building)
        {
            if (city == null || building == null || city.BelongForce == null)
                return;

            city.CollectWildPersons(sAutoRecruitCandidates);
            if (sAutoRecruitCandidates.Count == 0)
                return;

            // 【执行武将】人材府的工人不能被自己派出去登用（派走后当回合人材府就没人产出）；
            // 只有在全城找不到别的空闲武将时，才退回到"工人也可以被派"。
            sAutoRecruitExecutors.Clear();
            for (int i = 0; i < city.freePersons.Count; i++)
            {
                Person p = city.freePersons[i];
                if (p == null)
                    continue;
                if (building.Workers != null && building.Workers.Contains(p))
                    continue;
                sAutoRecruitExecutors.Add(p);
            }
            if (sAutoRecruitExecutors.Count == 0)
            {
                for (int i = 0; i < city.freePersons.Count; i++)
                {
                    Person p = city.freePersons[i];
                    if (p != null)
                        sAutoRecruitExecutors.Add(p);
                }
            }
            if (sAutoRecruitExecutors.Count == 0)
                return;

            // 【单回合上限】按人材府的工人数换登用次数（至少 1 次）。
            // 旧实现会把本城若有在野武将全部一次性登用，既不真实也会把全城空闲武将占空。
            int maxPerTurn = building.Workers != null ? building.Workers.Count : 0;
            if (maxPerTurn <= 0)
                maxPerTurn = 1;

            int recruited = 0;
            // 用快照正序遍历：JobRecruitPerson 成功后会从原 wildPersons 移除目标，
            // 原先「按原列表下标倒序」在跨两个列表后容易跳项/漏人。
            for (int i = 0; i < sAutoRecruitCandidates.Count && recruited < maxPerTurn; i++)
            {
                Person target = sAutoRecruitCandidates[i];
                if (!CanAutoRecruitTarget(city, target))
                    continue;

                Person recommandPerson = ForceAI.CounsellorRecommendRecruitPerson(sAutoRecruitExecutors, target, null);
                if (recommandPerson == null)
                    continue;

                // out dispatched 区分"真的派出"与"被前置校验拦下"（禁仕官 / 君主 / 目标无城）：
                // 没派出就不占名额、不算这一回合做了事。
                city.JobRecruitPerson(recommandPerson, target, out bool dispatched);
                if (!dispatched)
                    continue;

                // 执行武将已被占用（同城当场结算会把它从 freePersons 摘掉），
                // 快照里也要同步摘掉，避免同一人一回合被派给多个目标。
                sAutoRecruitExecutors.Remove(recommandPerson);
                recruited++;
            }
        }

        /// <summary>
        /// 人材府自动登用的目标筛选：只登"真的能登"的在野武将。
        /// </summary>
        /// <param name="city">人材府所在城</param>
        /// <param name="target">候选目标</param>
        /// <returns>可以尝试登用返回 true</returns>
        static bool CanAutoRecruitTarget(City city, Person target)
        {
            if (target == null || !target.IsAlive || target.IsDead)
                return false;
            // 只登在野：君主 / 特殊武将 / 其它身份都不在自动登用范围
            if (!target.IsWild)
                return false;
            if (target.IsSpecialPerson || target.IsActiveGovernor)
                return false;
            if (city.BelongForce == null)
                return false;
            // 【禁仕官】半年内被本势力拒绝过的人不该反复尝试 —— 这是"一会成功一会失败"的根源
            if (target.IsBannedFrom(city.BelongForce))
                return false;
            // 已被我方派出登用的目标不重复派人（对应 Force.IsRecruitingTarget）
            if (city.BelongForce.IsRecruitingTarget(target))
                return false;
            return true;
        }

        /// <summary>
        /// 回合结束搜索
        /// </summary>
        /// <param name="scenario"></param>
        /// <returns></returns>
        void OnCityTurnEnd(City city, Scenario scenario)
        {
            if (city.BelongCorps == null)
                return;
            // 【性能】原 ForEach(lambda) 捕获 city，改为按下标遍历。
            for (int bi = 0; bi < city.allBuildings.Count; bi++)
            {
                Building building = city.allBuildings[bi];
                if (building == null || !building.isComplate)
                    continue;

                BuildingType buildingType = building.BuildingType;
                switch (buildingType.kind)
                {
                    // 自动搜索
                    case (int)BuildingKindType.RecruitBuilding:
                        if (building.Workers != null)
                        {
                            AutoRecruitFromBuilding(city, building);

                            // 【性能】原 ForEach(lambda) 捕获 city，改为按下标遍历
                            //（SangoObjectList 原为倒序，这里保持一致）。
                            for (int wi = building.Workers.Count - 1; wi >= 0; wi--)
                            {
                                Person worker = building.Workers[wi];
                                if (worker == null) continue;
                                CityPersonSearchingEvent te = RenderEvent.Instance.Create<CityPersonSearchingEvent>();
                                te.Init(city, worker);
                                te.searchingType = 1;
                                RenderEvent.Instance.Add(te);
                            }
                        }
                        break;
                }
            }

        }

        /// <summary>
        /// 回合收入
        /// </summary>
        /// <param name="scenario"></param>
        /// <returns></returns>
        void OnCityTurnStart(City city, Scenario scenario)
        {
            if (city.BelongCorps == null)
                return;

            // 获取收入
            // 【性能】原 ForEach(lambda) 捕获 city，改为按下标遍历。
            for (int bi = 0; bi < city.allBuildings.Count; bi++)
            {
                Building building = city.allBuildings[bi];
                if (building == null || !building.isComplate)
                    continue;

                BuildingType buildingType = building.BuildingType;
                switch (buildingType.kind)
                {
                    case (int)BuildingKindType.Barracks:
                        if (building.AccumulatedProduct > 0)
                        {
                            int recruits = building.AccumulatedProduct;
                            if (scenario.Variables.hantuPopulationEnabled)
                            {
                                recruits = Math.Min(recruits, HantuPopulation.RecruitLimit(city));
                                recruits = Math.Min(recruits, city.TroopsLimit - city.troops);
                                if (recruits > 0)
                                {
                                    int previousTroops = city.troops;
                                    int currentTroops = city.AddTroops(recruits);
                                    recruits = currentTroops - previousTroops;
                                    if (recruits > 0)
                                    {
                                        HantuPopulation.ChargeRecruitment(city, recruits);
                                        city.morale = (int)(((long)previousTroops * city.morale + (long)recruits * 30) / currentTroops);
                                    }
                                }
                            }
                            else
                            {
                                city.AddTroops(recruits);
                            }
                            if (recruits > 0)
                            {
                                city.Render?.UpdateRender();
                                building.Render?.ShowInfo(recruits, (int)InfoType.Troop);
                            }
                            building.AccumulatedProduct = 0;
                        }
                        break;
                    case (int)BuildingKindType.BlacksmithShop:
                        if (building.AccumulatedProduct > 0)
                        {
                            int p = building.ProductItemId;
                            if (building.ProductItemId == 0)
                            {
                                // 设置产出
                                // 统计适应偏向
                                int[] levelTotal = new int[3] { 1, 1, 1 };
                                // 【性能】原 ForEach(lambda) 捕获 levelTotal，改为按下标遍历（2 处同模式）。
                                for (int pi = 0; pi < city.allPersons.Count; pi++)
                                {
                                    Person x = city.allPersons[pi];
                                    if (x == null) continue;
                                    levelTotal[0] += x.SpearLv;
                                    levelTotal[1] += x.HalberdLv;
                                    levelTotal[2] += x.CrossbowLv;
                                }
                                int totalWeaponNum = city.itemStore.GetNumber(new int[] { 2, 3, 4 });

                                int sumTotal = levelTotal[0] + levelTotal[1] + levelTotal[2];

                                for (int itemTypeId = 2; itemTypeId <= 4; itemTypeId++)
                                {
                                    int itemNum = city.itemStore.GetNumber(itemTypeId);
                                    int destNum = totalWeaponNum * levelTotal[itemTypeId - 2] / sumTotal;
                                    levelTotal[itemTypeId - 2] = Mathf.Max(1, (destNum - itemNum) / 100);
                                }

                                if (city.BelongCorps.GetAppointValue(Corps.AppointContentType.MakeItem_Spear) == 1)
                                {
                                    levelTotal[0] = 0;
                                }

                                if (city.BelongCorps.GetAppointValue(Corps.AppointContentType.MakeItem_Halberd) == 1)
                                {
                                    levelTotal[1] = 0;
                                }

                                if (city.BelongCorps.GetAppointValue(Corps.AppointContentType.MakeItem_Crossbow) == 1)
                                {
                                    levelTotal[2] = 0;
                                }

                                int targetIndex = GameRandom.RandomWeightIndex(levelTotal);
                                p = targetIndex + 2;
                            }

                            int produceNum = ApplyProduceItemCount(building, p, building.AccumulatedProduct);
                            city.AddItem(p, produceNum);
                            city.Render?.UpdateRender();
                            switch (p)
                            {
                                case 2:
                                    building.Render?.ShowInfo(produceNum, (int)InfoType.Spear);
                                    break;
                                case 3:
                                    building.Render?.ShowInfo(produceNum, (int)InfoType.Sword);
                                    break;
                                case 4:
                                    building.Render?.ShowInfo(produceNum, (int)InfoType.CrossBow);
                                    break;
                            }
                            building.AccumulatedProduct = 0;
                        }
                        break;
                    case (int)BuildingKindType.Stable:
                        if (building.AccumulatedProduct > 0)
                        {
                            int p = building.ProductItemId;
                            if (building.ProductItemId == 0)
                                p = 5;

                            int produceNum = ApplyProduceItemCount(building, p, building.AccumulatedProduct);
                            city.AddItem(p, produceNum);
                            city.Render?.UpdateRender();
                            building.Render?.ShowInfo(produceNum, (int)InfoType.Horse);
                            building.AccumulatedProduct = 0;
                        }
                        break;
                    case (int)BuildingKindType.BoatFactory:
                        if (building.AccumulatedProduct > 0)
                        {
                            int targetBoatId = building.ProductItemId;
                            if (building.ProductItemId == 0)
                            {
                                targetBoatId = 12;
                                ItemType _itemType = scenario.GetObject<ItemType>(targetBoatId);
                                if (!_itemType.IsValid(city.BelongForce))
                                {
                                    targetBoatId = 11;
                                }
                            }

                            ItemType itemType = scenario.GetObject<ItemType>(targetBoatId);
                            int produceNum = ApplyProduceItemCount(building, itemType.storeKind, building.AccumulatedProduct);
                            city.AddItem(itemType.storeKind, produceNum);
                            city.Render?.UpdateRender();
                            building.Render?.ShowInfo(produceNum, targetBoatId);
                            building.AccumulatedProduct = 0;
                        }
                        break;
                    case (int)BuildingKindType.MechineFactory:
                        if (building.AccumulatedProduct > 0)
                        {
                            int p = building.ProductItemId;

                            if (building.ProductItemId == 0)
                            {
                                int monsterNum = city.itemStore.GetNumber((int)ItemStoreKindType.Helepolis);
                                int towerNum = city.itemStore.GetNumber((int)ItemStoreKindType.Catapult);

                                int tagetItemId;
                                int totalNum;
                                ItemType targetItemType;
                                if (towerNum > monsterNum)
                                {
                                    tagetItemId = 7;
                                    totalNum = monsterNum;
                                    targetItemType = scenario.GetObject<ItemType>(tagetItemId);
                                    if (!targetItemType.IsValid(city.BelongForce))
                                        tagetItemId--;
                                }
                                else
                                {
                                    tagetItemId = 9;
                                    totalNum = towerNum;
                                    targetItemType = scenario.GetObject<ItemType>(tagetItemId);
                                    if (!targetItemType.IsValid(city.BelongForce))
                                        tagetItemId--;
                                }

                                p = tagetItemId;
                            }

                            ItemType itemType = scenario.GetObject<ItemType>(p);
                            int produceNum = ApplyProduceItemCount(building, itemType.storeKind, building.AccumulatedProduct);
                            city.AddItem(itemType.storeKind, produceNum);
                            city.Render?.UpdateRender();
                            building.Render?.ShowInfo(produceNum, p - 1);
                            building.AccumulatedProduct = 0;
                        }
                        break;
                    case (int)BuildingKindType.MilitaryOffice:

                        if (building.AccumulatedProduct > 0)
                        {
                            float targetSecurity = 90;
                            float targetMorale = 100;
                            if (city.IsBorderCity)
                                targetMorale = city.MaxMorale;

                            float securityP = Math.Max(0, city.security - 50) / (targetSecurity - 50);
                            float moraleP = city.morale / targetMorale;

                            if (moraleP <= securityP)
                            {
                                city.AddMorale(GameRandom.Range(building.AccumulatedProduct, building.AccumulatedProduct * 3));
                                city.Render?.UpdateRender();
                                building.Render?.ShowInfo(building.AccumulatedProduct, (int)InfoType.Morale);
                            }
                            else
                            {
                                city.AddSecurity(GameRandom.Range(building.AccumulatedProduct / 2, building.AccumulatedProduct));
                                city.Render?.UpdateRender();
                                building.Render?.ShowInfo(building.AccumulatedProduct, (int)InfoType.Security);
                            }

                            // 【性能】两条 ForEach(lambda) 都捕获 building，改为按下标遍历。
                            if (city.portList != null)
                            {
                                for (int pi = 0; pi < city.portList.Count; pi++)
                                {
                                    City x = city.portList[pi];
                                    if (x == null) continue;
                                    x.AddMorale(GameRandom.Range(building.AccumulatedProduct / 2, building.AccumulatedProduct));
                                    x.Render?.UpdateRender();
                                    building.Render?.ShowInfo(building.AccumulatedProduct, (int)InfoType.Morale);
                                }
                            }
                            if (city.gateList != null)
                            {
                                for (int gi = 0; gi < city.gateList.Count; gi++)
                                {
                                    City x = city.gateList[gi];
                                    if (x == null) continue;
                                    x.AddMorale(GameRandom.Range(building.AccumulatedProduct / 2, building.AccumulatedProduct));
                                    x.Render?.UpdateRender();
                                    building.Render?.ShowInfo(building.AccumulatedProduct, (int)InfoType.Morale);
                                }
                            }
                            building.AccumulatedProduct = 0;
                        }
                        break;
                }
            }

            // 【必须用 IsPlayerControl，不能用 IsPlayer】
            //
            // IsPlayer 是**势力级**（Corps.cs:30 = BelongForce.IsPlayer），玩家势力的每个军团都为 true；
            // 而"委任军团"（number != 1）的城是由 AI 代管的 —— Corps.Run 只在 IsPlayerControl
            // 时才把控制权交回玩家（Corps.cs:811），玩家根本不会去点「自动委任工作」这个开关，
            // 于是 GetExtensionData<bool>("AppointWorking") 恒为 false。
            //
            // 用 IsPlayer 判定 => 委任军团的城每回合都从这里 return => 建筑 Workers 永远为空
            // => OnBuildingTurnEnd 的 hasWorker 恒为 false => 整段
            //    「功绩 / 经验 / 势力技巧点」结算被跳过（:680-709，技巧点在 :708）=> 技巧值不涨。
            // 这与玩家观察到的"委任军团干活了但势力技巧值没加"完全对应。
            //
            // 改用 IsPlayerControl（IsPlayer && number == 1）后：玩家亲控的主军团仍等玩家手动开启，
            // 委任军团与真正的 AI 势力一样自动派工，口径与 Corps.Run 一致。
            if (city.BelongCorps.IsPlayerControl && !city.GetExtensionData<bool>("AppointWorking"))
                return;

            AppointWorking(city, scenario);
        }

        public override void OnEnter()
        {
            base.OnEnter();
            // 有多种产出的时候,需要设置产出界面
            if (TargetBuilding.BuildingType.productItems != null && TargetBuilding.BuildingType.productItems.Length > 0)
                Window.Instance.Open(windowName + "_product");
            else
                Window.Instance.Open(windowName);
        }

        public override void OnDestroy()
        {
            base.OnDestroy();
            if (TargetBuilding.BuildingType.productItems != null && TargetBuilding.BuildingType.productItems.Length > 0)
                Window.Instance.Close(windowName + "_product");
            else
                Window.Instance.Close(windowName);
        }

        public void SetBuildingWorker(Building building, List<Person> workers)
        {
            if (building.Workers == null)
            {
                building.Workers = new SangoObjectList<Person>();
            }

            building.RemoveAllWorkers();

            foreach (var worker in workers)
            {
                building.AddWorker(worker);
            }
        }

        static int[][] CityBuildingTemplate = new int[][] {
            // 后方城市
            new int[] {
                // 基础建筑
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Barracks,
                (int)BuildingKindType.BlacksmithShop,
                (int)BuildingKindType.MilitaryOffice,
        //        (int)BuildingKindType.TrainTroopBuilding,
                (int)BuildingKindType.RecruitBuilding,
                (int)BuildingKindType.Farm,// 10小城

                (int)BuildingKindType.MechineFactory,
                (int)BuildingKindType.Market, // 12小城

                (int)BuildingKindType.Stable,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,// 16中城

                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.BoatFactory,
                (int)BuildingKindType.Farm,// 20中城

                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,// 24大城

                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,// 28巨巨城
            },

            // 边境城市
            new int[] {
                // 基础建筑
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Barracks,
                (int)BuildingKindType.BlacksmithShop,
                (int)BuildingKindType.MilitaryOffice,
      //          (int)BuildingKindType.TrainTroopBuilding,
                (int)BuildingKindType.RecruitBuilding,
                (int)BuildingKindType.Farm,// 10小城

                (int)BuildingKindType.MechineFactory,
                (int)BuildingKindType.Market, // 12小城

                (int)BuildingKindType.Stable,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,// 16中城

                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.BoatFactory,
                (int)BuildingKindType.Farm,// 20中城

                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,// 24大城

                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,// 28巨巨城
            },

            // 后方港口城市
            new int[] {
                // 基础建筑
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Barracks,
                (int)BuildingKindType.BlacksmithShop,
                (int)BuildingKindType.MilitaryOffice,
       //         (int)BuildingKindType.TrainTroopBuilding,
                (int)BuildingKindType.RecruitBuilding,
                (int)BuildingKindType.Farm,// 10小城

                (int)BuildingKindType.MechineFactory,
                (int)BuildingKindType.BoatFactory, // 12小城

                (int)BuildingKindType.Stable,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,// 16中城

                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Farm,// 20中城

                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,// 24大城

                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,// 28巨巨城
            },

             // 边境港口城市
            new int[] {
                // 基础建筑
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Barracks,
                (int)BuildingKindType.BlacksmithShop,
                (int)BuildingKindType.MilitaryOffice,
          //      (int)BuildingKindType.TrainTroopBuilding,
                (int)BuildingKindType.RecruitBuilding,
                (int)BuildingKindType.Farm,// 10小城

                (int)BuildingKindType.MechineFactory,
                (int)BuildingKindType.BoatFactory, // 12小城

                (int)BuildingKindType.Stable,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,// 16中城

                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,// 20中城

                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,// 24大城

                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,
                (int)BuildingKindType.Farm,
                (int)BuildingKindType.Market,// 28巨巨城
            },
        };
    }
}
