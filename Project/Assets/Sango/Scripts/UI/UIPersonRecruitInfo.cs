using Sango.Core.Player;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

using Sango.Core; namespace Sango.UI
{
    public class UIPersonRecruitInfo : UGUIWindow
    {
        public Text titleText;
        public UIPersonItem personItem;
        public UIStatusItem statusItem;
        public UITextField ageText;
        public UITextField sexText;
        public UITextField featureText;
        public UITextField featureDescriptionText;
        public UITextField[] abilityLevel;
        public Text descriptionText;

        public GameObject btnGroup_1;
        public GameObject btnGroup_2;

        public Button recruitBtn1;
        public Button recruitBtn2;
        /// <summary>收押按钮（君主不可用）。需要在 prefab window_person_recruit_info 上绑定该按钮</summary>
        public Button detainBtn;
    
        PersonRecruit personRecruit;
        public override void OnOpen()
        {
            base.OnOpen();
            btnGroup_1.gameObject.SetActive(false);
            btnGroup_2.gameObject.SetActive(false);
            personRecruit = GameSystem.GetSystem<PersonRecruit>();

            // 规则：君主(主公)不可被登用/收押，只保留"释放"与"斩首"
            if (personRecruit.target != null && personRecruit.target.IsGovernor)
            {
                titleText.text = "敌方君主";
                // 释放 / 斩首按钮都在 btngroup2 内：必须显示该组，
                // 否则君主俘虏会两个按钮组都不显示，玩家无按钮可点，只能卡死在窗口里。
                btnGroup_2.gameObject.SetActive(true);
                if (recruitBtn2 != null)
                    recruitBtn2.interactable = false;
                if (detainBtn != null)
                    detainBtn.interactable = false;
                SetPerson(personRecruit.target);
                return;
            }

            if (personRecruit.recruitType == 0)
            {
                titleText.text = "发现武将";
                btnGroup_1.gameObject.SetActive(true);
                recruitBtn1.interactable = true;
            }
            else
            {
                titleText.text = "登庸武将";
                btnGroup_2.gameObject.SetActive(true);
                recruitBtn2.interactable = true;
            }

            SetPerson(personRecruit.target);

            if (personRecruit.IsTryExhausted)
            {
                recruitBtn1.interactable = false;
                recruitBtn2.interactable = false;
            }
        }

        public void OnCancel()
        {
            personRecruit.Cancel();
        }

        public void OnRecruit()
        {
            personRecruit.RecruitTarget();
            // 用 IsTryExhausted 而不是 tryLimit <= 0：
            // 俘虏处置走"不限次数"（PersonRecruit.UnlimitedTry = -1），
            // 直接比较 <= 0 会在第一次点击后就把按钮锁死。
            if (personRecruit.IsTryExhausted)
            {
                recruitBtn1.interactable = false;
                recruitBtn2.interactable = false;
            }
        }

        public void OnRecruit2()
        {
            personRecruit.RecruitTarget2();
            // 同上：不限次数模式下不能锁按钮
            if (personRecruit.IsTryExhausted)
            {
                recruitBtn1.interactable = false;
                recruitBtn2.interactable = false;
            }
        }

        public void OnRelease()
        {
            personRecruit.ReleaseTarget();
        }

        public void OnKill()
        {
            personRecruit.KillTarget();
        }

        public void OnDetain()
        {
            personRecruit.DetainTarget();
        }

        public void SetPerson(Person person)
        {
            personItem.SetPerson(person);
            statusItem.SetPerson(person);
            ageText.text = person.Age.ToString();
            sexText.text = PersonSortFunction.SortBySex.GetValueStr(person);
            // 只显示**生效**的第一个特技（超出剧本上限的特技不展示）
            if (person.ActiveFeatureCount > 0)
            {
                // 第 1 槽未解锁：名字置灰，说明行改成"怎么解锁"
                bool unlocked = person.IsFeatureSlotUnlocked(0);
                featureText.text = Person.GetFeatureDisplayName(person, 0);
                if (unlocked)
                {
                    featureDescriptionText.text = person.FeatureList[0].desc;
                }
                else
                {
                    string tip = person.GetFeatureUnlockDesc(0);
                    if (string.IsNullOrEmpty(tip))
                        tip = "未解锁";
                    featureDescriptionText.text = $"<color=#6D6D6D>{tip}（未解锁）</color>";
                }
            }
            else
            {
                featureText.text = "";
                featureDescriptionText.text = "";
            }

            List<PersonSortFunction.SortTitle> sortTitles = new List<PersonSortFunction.SortTitle>()
            {
                PersonSortFunction.SortBySpearLv,
                PersonSortFunction.SortByHalberdLv,
                PersonSortFunction.SortByCrossbowLv,
                PersonSortFunction.SortByRideLv,
                PersonSortFunction.SortByMachineLv,
                PersonSortFunction.SortByWaterLv,
            };

            for (int i = 0; i < sortTitles.Count; i++)
            {
                abilityLevel[i].SetTitle(sortTitles[i].name).SetText(sortTitles[i].GetValueStr(person));
            }

            descriptionText.text = PersonSortFunction.SortByDescription.GetValueStr(person);
        }
    }
}