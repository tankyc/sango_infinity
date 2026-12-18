using Sango.UI;
using System.Collections.Generic;

namespace Sango.Core.Player
{
    /// <summary>
    /// 俘虏交换（城池菜单命令）—— 对应原版 `PersonOrderId_Exchange`（0x14）。
    ///
    /// 【与"赎回俘虏"的区别】原版没有单独的赎买命令，赎回只是交换的一种退化形态
    /// （`release == nullptr` 时只索要、不带回）。本命令同时覆盖两种用法：
    /// UI 里选中"我方交出的俘虏"即为交换，不选则只索要。
    /// </summary>
    [GameSystem]
    public class CityDiplomacyExchange : CityDiplomacyBase
    {
        public CityDiplomacyExchange()
        {
            customTitleName = "俘虏交换";

            customMenuName = "外交/俘虏交换";
            customMenuOrder = 3600;

            // 复用结盟窗口（目标势力 / 使者 / 金额 / 确认），标题由 customTitleName 区分
            windowName = "window_city_diplomacy_alliance";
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
                if (TargetCity == null || TargetCity.BelongCorps == null)
                    return false;

                if (TargetCity.freePersons.Count <= 0)
                    return false;

                // 我方被关押的俘虏，或我方关押的他国俘虏，任一非空即可发起交换/索还
                Force force = TargetCity.BelongForce;
                if (force == null)
                    return false;

                bool hasOwnCaptive = false;
                if (force.BeCaptiveList != null)
                {
                    for (int i = 0; i < force.BeCaptiveList.Count; i++)
                    {
                        Person cap = force.BeCaptiveList[i];
                        if (cap != null && cap.IsAlive && !cap.IsDead && cap.IsPrisoner)
                        {
                            hasOwnCaptive = true;
                            break;
                        }
                    }
                }
                if (!hasOwnCaptive && !DiplomacyActionExchange.HasAnyCaptiveHeldByForce(force))
                    return false;

                if (TargetCity.BelongCorps.ActionPoint < TargetCity.GetJobCostAP(CityJobType.Alliance))
                    return false;

                if (force.diplomacyBanTimer > 0)
                    return false;

                // 【去掉 gold >= 1000】俘虏交换只是"以人换人"，执行侧
                // DiplomacyActionExchange 里没有任何资金扣减；原先的门禁凭空要求 1000 金，
                // 资金不足时按钮白灰。
                return true;
            }
        }

        public override void OnEnter()
        {
            Activate();
            gold = 1000;
            targetForces.Clear();
            personList.Clear();
            customBelongForceTitleList = new List<ObjectSortTitle>()
            {
                ForceSortFunction.SortByName,
                ForceSortFunction.SortByLeader,
                ForceSortFunction.GetSortByDistanceDay(TargetCity)
            };

            Window.Instance.Open(windowName);
        }

        public override void OnDestroy()
        {
            Deactivate();
            Window.Instance.Close(windowName);
        }

        public override void DoJob()
        {
            if (personList.Count <= 0 || targetForces.Count <= 0)
                return;

            DiplomacyManager diplomacyManager = GameSystem.GetSystem<DiplomacyManager>();
            DiplomacyActionBase action = diplomacyManager.CreateDiplomacyAction(
                DiplomacyActionType.Exchange, TargetCity.BelongForce, targetForces[0], personList[0], gold);

            if (action == null)
                return;

            diplomacyManager.DispatchDiplomat(action);

            // 【先退出命令，再播台词】Done() 挂回调会被 GameDialog 静默丢弃，导致命令不退出、回合卡死
            Done();
            GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay, "交给我吧, 保证完成任务!!", null, null, personList[0], 5);
        }
    }
}
