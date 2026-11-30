using Sango.UI;
using System;
using System.Collections.Generic;
using ContextMenu = Sango.UI.ContextMenu;

namespace Sango.Core.Player
{
    /// <summary>
    /// 建筑升级
    /// </summary>
    [GameSystem]
    public class BuildingActionUpgrade : BuildingActionBase
    {
        public List<Person> personList = new List<Person>();
        public BuildingType TargetUpgradeType;
        public int wonderBuildCounter = 0;
        public string customTitleName;
        public List<ObjectSortTitle> customTitleList;

        public BuildingActionUpgrade()
        {
            customMenuName = "升级";
            customMenuOrder = 0;

            customTitleName = "建筑升级";
            customTitleList = new List<ObjectSortTitle>()
            {
                PersonSortFunction.SortByName,
                PersonSortFunction.SortByPolitics,
            };

        }
        public override bool IsValid
        {
            get
            {
                if (TargetBuilding == null || TargetBuilding.BuildingType == null || TargetBuilding.BelongCity == null)
                    return false;
                TargetUpgradeType = Scenario.Cur.GetObject<BuildingType>(TargetBuilding.BuildingType.nextId);
                // 【防御】建筑类型没有下一级（nextId 无对应数据）时 TargetUpgradeType 为 null，
                // 后面的 cost 访问会空引用；此类建筑不应把"升级"菜单显示出来。
                if (TargetUpgradeType == null)
                    return false;
                return TargetBuilding.BelongCity.freePersons.Count > 0 && 
                    TargetBuilding.BelongCity.gold >= TargetUpgradeType.cost &&
                    !TargetBuilding.isWorking && TargetBuilding.BelongCorps.ActionPoint >= JobType.GetJobCostAP((int)CityJobType.UpgradeBuilding);
            }
        }
        protected override void OnBuildingContextMenuShow(IContextMenuData menuData, BuildingBase building)
        {
            if (building.BelongForce != null && building.BelongForce.IsPlayer && building.BelongForce == Scenario.Cur.CurRunForce)
            {
                TargetBuilding = building;
                if (building.isComplate && !building.isUpgrading && building.BuildingType.nextId > 0)
                {
                    menuData.Add(customMenuName, customMenuOrder, null, OnClickMenuItem, IsValid);
                }
            }
        }

        public void UpdateJobValue()
        {
            if (personList.Count <= 0)
                return;

            int buildAbility = GameUtility.Method_PersonBuildAbility(personList.ToArray());
            // 【防御】武将建造能力为 0 时下面 % / 除法都会抛 DivideByZeroException
            if (buildAbility <= 0)
                return;
            int turnCount = TargetUpgradeType.durabilityLimit % buildAbility == 0 ? 0 : 1;
            wonderBuildCounter = Math.Min(Scenario.Cur.Variables.BuildMaxTurn, TargetUpgradeType.durabilityLimit / buildAbility + turnCount);
        }

        public override void OnEnter()
        {
            ContextMenu.CloseAll();
            base.OnEnter();
            //TargetBuilding.OnFall(null);
            //Done();
            // 【防御】建筑 / 建筑类型数据缺失时直接结束系统，避免下面 BuildingType.nextId 空引用
            if (TargetBuilding == null || TargetBuilding.BuildingType == null)
            {
                Sango.Log.Error("*[建筑] 升级系统缺少目标建筑或建筑类型，已中止");
                Done();
                return;
            }
            personList.Clear();
            TargetUpgradeType = Scenario.Cur.GetObject<BuildingType>(TargetBuilding.BuildingType.nextId);
            if (TargetUpgradeType == null || TargetBuilding.BelongCity == null)
            {
                Sango.Log.Error($"*[建筑] 升级目标数据缺失: 建筑={TargetBuilding.Name} 下一级类型={TargetBuilding.BuildingType.nextId}");
                Done();
                return;
            }

            Person[] ps = ForceAI.CounsellorRecommendBuild(TargetBuilding.BelongCity.freePersons, TargetUpgradeType);
            // 【防御】没有合适的推荐武将时 ForceAI 返回 null（例如可派武将能力全部为 0），
            // 直接 foreach 会空引用。此时保持空列表进入界面，让玩家自行选择或不指派。
            if (ps != null)
            {
                foreach (Person p in ps)
                {
                    if (p != null)
                        personList.Add(p);
                }
            }
            UpdateJobValue();
            Window.Instance.Open("window_building_upgrade");

        }


        public override void OnDestroy()
        {
            base.OnDestroy();
            Window.Instance.Close("window_building_upgrade");
        }

        public void DoJob()
        {
            TargetBuilding.BelongCity.JobUpgradeBuilding(TargetBuilding as Building, personList.ToArray(), TargetUpgradeType, wonderBuildCounter);
            Done();
        }

        public override void HandleEvent(CommandEventType eventType, Cell cell, UnityEngine.Vector3 clickPosition, bool isOverUI)
        {

            switch (eventType)
            {
                case CommandEventType.Cancel:
                case CommandEventType.RClick:
                    {
                        Exit();
                        break;
                    }
            }
        }

    }
}
