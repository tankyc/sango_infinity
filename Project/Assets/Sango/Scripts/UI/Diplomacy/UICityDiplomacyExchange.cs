using System;
using System.Collections.Generic;
using Sango.Core;
using Sango.Core.Player;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    [Serializable]
    public class DiplomacyPersonCard
    {
        public UIPersonItem portrait;
        public UIStatusItem stats;
        public Text empty;

        public void Show(Person person, string placeholder)
        {
            portrait.SetPerson(person);
            stats.gameObject.SetActive(person != null);
            if (person != null)
                stats.SetPerson(person);
            empty.gameObject.SetActive(person == null);
            empty.text = placeholder;
        }
    }

    public class UICityDiplomacyExchange : UGUIWindow
    {
        public Text windowTitle;
        public UITextField target, relationship, days, gold, actionPoints;
        public Slider goldSlider;
        public DiplomacyPersonCard request, offer, envoy;
        public Button requestButton, offerButton, clearRequest, clearOffer, confirm;
        public Text summary;

        CityDiplomacyExchange command;
        City City => command.TargetCity;

        public override void OnOpen(params object[] objects)
        {
            command = (CityDiplomacyExchange)objects[0];
            windowTitle.text = command.customTitleName;
            Refresh();
        }

        public override void OnRefresh()
        {
            Force other = command.OtherForce;
            Person diplomat = command.personList.Count == 0 ? null : command.personList[0];
            bool ransom = command.IsRansom;
            bool hasChoice = other != null && command.GetCandidates(!ransom).Count > 0;
            requestButton.interactable = ransom || hasChoice;
            offerButton.interactable = !ransom || hasChoice;
            clearRequest.gameObject.SetActive(!ransom && command.RequestCaptive != null);
            clearOffer.gameObject.SetActive(ransom && command.OfferCaptive != null);

            request.Show(command.RequestCaptive, ransom ? "选择我方被俘武将" :
                other == null ? "请先选择交还武将" : hasChoice ? "可选我方被俘武将" : "对方未关押我方武将");
            offer.Show(command.OfferCaptive, !ransom ? "选择交还武将" :
                other == null ? "请先选择赎回武将" : hasChoice ? "可选一名武将交换" : "我方未关押对方武将");
            envoy.Show(diplomat, "选择本城出使武将");

            target.text = other?.Name ?? "待选择";
            relationship.text = other == null ? "—" : DiplomacyRules.FormatLike(City.BelongForce.GetLike(other));
            days.text = other?.CapitalCity == null ? "—" : $"{Math.Max(1, other.CapitalCity.Distance(City)) * 10}日";
            actionPoints.text = $"{City.GetJobCostAP(CityJobType.Alliance)}/{City.BelongCorps.ActionPoint}";
            RefreshGold();
        }

        void RefreshGold()
        {
            goldSlider.interactable = City.gold > 0;
            goldSlider.SetValueWithoutNotify(City.gold > 0 ? (float)command.gold / City.gold : 0);
            gold.text = $"{command.gold}/{City.gold}";
            confirm.interactable = command.CreateAction() != null;
            if (command.OtherForce == null)
                summary.text = command.IsRansom ? "选定赎回武将后，可加选交换武将。" : "选定交还武将后，可加选我方被俘武将。";
            else if (command.OfferCaptive == null && command.gold == 0)
                summary.text = "请指定赎金或选择一名武将交换。";
            else
                summary.text = DiplomacyActionExchange.GetCaptiveSummary(command.OfferCaptive, command.RequestCaptive)
                    + (command.gold == 0 ? "，不付赎金" : $"，成交时支付{command.gold}金");
        }

        public void OnSelectEnvoy()
        {
            GameSystem.GetSystem<PersonSelectSystem>().Start(City.freePersons, command.personList, 1, people =>
            {
                command.personList = people;
                Refresh();
            }, command.customTitleList, "选择使者");
        }

        public void OnSelectRequest() => SelectCaptive(true);
        public void OnSelectOffer() => SelectCaptive(false);
        public void OnClearRequest() => SetCaptive(true, null);
        public void OnClearOffer() => SetCaptive(false, null);

        void SelectCaptive(bool isRequest)
        {
            var candidates = command.GetCandidates(isRequest);
            if (candidates.Count == 0) return;
            var selected = new List<Person>();
            Person current = isRequest ? command.RequestCaptive : command.OfferCaptive;
            if (current != null) selected.Add(current);

            var columns = new List<ObjectSortTitle>
            {
                PersonSortFunction.SortByName,
                isRequest ? new PersonSortFunction.SortTitle
                {
                    name = "关押势力", width = 4.5f,
                    valueStrGetCall = p => DiplomacyActionExchange.GetHolder(p)?.Name ?? "",
                    valueSortFunc = (a, b) => SangoObject.Compare(DiplomacyActionExchange.GetHolder(a), DiplomacyActionExchange.GetHolder(b))
                } : PersonSortFunction.SortByBelongForce,
                PersonSortFunction.SortByCurrentCity,
                PersonSortFunction.SortByCommand, PersonSortFunction.SortByStrength,
                PersonSortFunction.SortByIntelligence, PersonSortFunction.SortByPolitics,
                PersonSortFunction.SortByGlamour
            };
            GameSystem.GetSystem<PersonSelectSystem>().Start(candidates, selected, 1, people =>
            {
                if (people.Count > 0) SetCaptive(isRequest, people[0]);
            }, columns, isRequest ? "选择赎回武将" : "选择交还武将");
        }

        void SetCaptive(bool isRequest, Person person)
        {
            command.SelectCaptive(isRequest, person);
            Refresh();
        }

        public void OnGoldCalculator()
        {
            if (City.gold <= 0) return;
            Window.Instance.Open("window_calculator", "赎金", command.gold, 0, City.gold, (Action<int>)SetGold, null);
        }

        public void OnGoldSliderValueChanged(float fraction) => SetGold(Mathf.RoundToInt(City.gold * fraction));

        void SetGold(int amount)
        {
            command.gold = Mathf.Clamp(amount, 0, City.gold);
            RefreshGold();
        }

        public void OnSure() => command.DoJob();
        public void OnCancel() => command.Exit();
    }
}
