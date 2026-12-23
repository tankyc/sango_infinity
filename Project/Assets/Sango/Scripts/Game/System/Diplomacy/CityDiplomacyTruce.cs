using Sango.UI;
using System.Collections.Generic;

namespace Sango.Core.Player
{
   [GameSystem]
    public class CityDiplomacyTruce : CityDiplomacyBase
    {
        public List<Person> counsellorRecommendList = new List<Person>();

        public CityDiplomacyTruce()
        {
            customTitleName = "停战";

            customMenuName = "外交/停战";
            customMenuOrder = 3300;
            windowName = "window_city_diplomacy_alliance";

        }

        public override bool IsValid
        {
            get
            {
                return TargetCity?.BelongCorps != null && TargetCity.freePersons.Count > 0 && TargetCity.gold > 0
                    && TargetCity.BelongCorps.ActionPoint >= TargetCity.GetJobCostAP(CityJobType.Alliance);
            }
        }

        public override void OnEnter()
        {
            // 每次进入都重置目标势力，避免沿用上一次的选择
            Activate();
            gold = System.Math.Min(2000, TargetCity.gold);
            targetForces.Clear();
            customBelongForceTitleList = new List<ObjectSortTitle>()
            {
                ForceSortFunction.SortByName,
                ForceSortFunction.SortByLeader,
                ForceSortFunction.GetSortByDistanceDay(TargetCity)
            };

            counsellorRecommendList.Clear();
            Person[] recommandList = ForceAI.CounsellorRecommendDiplomacy(TargetCity.freePersons);
            if (recommandList != null)
            {
                for (int i = 0; i < recommandList.Length; i++)
                {
                    counsellorRecommendList.Add(recommandList[i]);
                }
            }

            personList.Clear();
            if (counsellorRecommendList.Count > 0)
                personList.Add(counsellorRecommendList[0]);

            if (customTitleList == null)
            {
                customTitleList = new List<ObjectSortTitle>()
                {
                    PersonSortFunction.SortByName,
                    PersonSortFunction.GetSortByContainsInList("军师推荐", counsellorRecommendList),
                    PersonSortFunction.SortByPolitics,
                    PersonSortFunction.SortByGlamour,
                };
            }
            Window.Instance.Open(windowName);
        }

        public override void OnDestroy()
        {
            Deactivate();
            Window.Instance.Close(windowName);
        }

        public override void DoJob()
        {
            if (personList.Count == 0 || targetForces.Count == 0) return;
            var manager = GameSystem.GetSystem<DiplomacyManager>();
            var action = manager.CreateDiplomacyAction(DiplomacyActionType.Truce, TargetCity.BelongForce,
                targetForces[0], personList[0], gold);
            if (!TryDispatch(manager, action)) return;

            // 【先退出命令，再播台词】Done() 挂回调会被 GameDialog 静默丢弃，导致命令不退出、回合卡死
            Done();
            GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay, "交给我吧, 保证完成任务!!", null, null, personList[0], 5);
        }
    }
}