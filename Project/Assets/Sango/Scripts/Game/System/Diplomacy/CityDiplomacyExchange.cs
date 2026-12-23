using Sango.UI;
using System.Collections.Generic;

namespace Sango.Core.Player
{
    /// <summary>交换先选我方关押的武将，赎回先选我方被俘的武将。另一方人选均可省略。</summary>
    [GameSystem]
    public class CityDiplomacyExchange : CityDiplomacyBase
    {
        public virtual bool IsRansom => false;
        public Person RequestCaptive { get; private set; }
        public Person OfferCaptive { get; private set; }
        public Force OtherForce { get; private set; }

        public CityDiplomacyExchange()
        {
            customTitleName = "俘虏交换";
            customMenuName = "外交/俘虏交换";
            customMenuOrder = 3600;
            windowName = "window_city_diplomacy_exchange";
            customTitleList = new List<ObjectSortTitle>
            {
                PersonSortFunction.SortByName,
                PersonSortFunction.SortByPolitics,
                PersonSortFunction.SortByIntelligence,
                PersonSortFunction.SortByGlamour
            };
        }

        bool CanNegotiate(Force other)
        {
            return other != null && other != TargetCity.BelongForce && other.IsAlive
                && other.mGovernor?.BelongCity != null && other.mGovernor.BelongCity == other.CapitalCity
                && !ForceAI.IsInDiplomacyImmunity(TargetCity.BelongForce, other.Id);
        }

        public override bool IsValid => TargetCity?.BelongCorps != null && TargetCity.BelongForce != null
            && TargetCity.freePersons.Count > 0 && TargetCity.BelongForce.diplomacyBanTimer <= 0
            && TargetCity.BelongCorps.ActionPoint >= TargetCity.GetJobCostAP(CityJobType.Alliance)
            && GetCandidates(IsRansom).Count > 0;

        public List<Person> GetCandidates(bool request)
        {
            Force own = TargetCity.BelongForce;
            var candidates = new List<Person>();
            if (request != IsRansom)
            {
                if (!CanNegotiate(OtherForce))
                    return candidates;
                return request
                    ? DiplomacyActionExchange.CollectCaptivesHeldBy(own, OtherForce)
                    : DiplomacyActionExchange.CollectCaptivesHeldBy(OtherForce, own);
            }

            // BeCaptiveList 是各势力在外被俘的武将，含随军俘虏。
            if (request)
            {
                foreach (Person p in own.BeCaptiveList)
                    if (p?.BelongForce == own && CanNegotiate(DiplomacyActionExchange.GetHolder(p)))
                        candidates.Add(p);
            }
            else
            {
                Scenario.Cur.forceSet.ForEach(other =>
                {
                    if (!CanNegotiate(other)) return;
                    foreach (Person p in other.BeCaptiveList)
                        if (p?.BelongForce == other && DiplomacyActionExchange.GetHolder(p) == own)
                            candidates.Add(p);
                });
            }
            return candidates;
        }

        public void SelectCaptive(bool request, Person person)
        {
            if (request == IsRansom)
            {
                Force other = request ? DiplomacyActionExchange.GetHolder(person) : person?.BelongForce;
                if (other != OtherForce)
                {
                    OtherForce = other;
                    OfferCaptive = RequestCaptive = null;
                }
            }
            if (request)
                RequestCaptive = person;
            else
                OfferCaptive = person;
        }

        public override void OnEnter()
        {
            gold = IsRansom ? System.Math.Min(1000, System.Math.Max(0, TargetCity.gold)) : 0;
            OtherForce = null;
            RequestCaptive = OfferCaptive = null;
            personList.Clear();
            Window.Instance.Open(windowName, this);
        }

        public DiplomacyActionExchange CreateAction()
        {
            if (personList.Count != 1 || !TargetCity.freePersons.Contains(personList[0])
                || personList[0].BelongCity != TargetCity
                || (IsRansom ? RequestCaptive == null : OfferCaptive == null)
                || (OfferCaptive == null && gold <= 0) || !CanNegotiate(OtherForce)
                || TargetCity.BelongForce.diplomacyBanTimer > 0
                || TargetCity.BelongCorps.ActionPoint < TargetCity.GetJobCostAP(CityJobType.Alliance))
                return null;

            var action = new DiplomacyActionExchange(TargetCity.BelongForce, OtherForce, personList[0], gold,
                OfferCaptive, RequestCaptive);
            return action.CanPerform() ? action : null;
        }

        public override void DoJob()
        {
            var action = CreateAction();
            if (action == null || !GetSystem<DiplomacyManager>().DispatchDiplomat(action))
                return;

            Done();
            GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay, "在下这就出发，定当尽力交涉！", null, null, action.Diplomat, 5);
        }
    }

    [GameSystem]
    public class CityDiplomacyRansom : CityDiplomacyExchange
    {
        public override bool IsRansom => true;

        public CityDiplomacyRansom()
        {
            customTitleName = "赎回俘虏";
            customMenuName = "外交/赎回俘虏";
            customMenuOrder = 3650;
        }
    }
}
