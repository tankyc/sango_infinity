using Sango.Core.Player;
using System.Collections.Generic;
using UnityEngine.UI;

using Sango.Core;
using UnityEngine;

namespace Sango.UI
{
    public class UIPersonInformation : UGUIWindow
    {
        public Text windiwTitle;

        public Toggle[] tabs;

        public UIObjectList uIObjectList;

        public UIPersonItem personItems;
        public UIStatusItem statusItem;

        public UITextField nameLabel;

        // state
        public UITextField forceNameLabel;
        public UITextField corpsNameLabel;
        public UITextField belongCityLabel;
        public UITextField whereLabel;
        public UITextField stateLabel;
        public UITextField loyaltyLabel;
        public UITextField meritLabel;
        public UITextField officialLabel;
        public UITextField troopsLimitLabel;
        public UITextField costLabel;
        public UITextField missionLabel;
        public UITextField missionTargetLabel;
        public UITextField dayLabel;
        public UITextField actionoverLabel;
        public UITextField levelLabel;
        public UITextField expLabel;

        // feature
        public UITextField featureLabel;
        CreatePool<UITextField> featureObjectPool;

        // personal
        public UITextField personalityLabel;
        public UITextField ageLabel;
        public UITextField sexLabel;
        public UITextField injuryyLabel;
        public UITextField itemCountLabel;
        public UITextField staminaLabel;
        public UITextField[] troopTypeLvLabel;
        public Image[] troopTypeLvExpProgress;
        //public UITextField featureLabel;
        //public UITextField featureDescLabel;

        // relationship
        public UITextField fatherLabel;
        public UITextField motherLabel;
        public UIPersonItem spousePersonItem;
        public UIPersonItem[] brotherPersonItem;

        // biographies
        public UITextField descLabel;

        Person Target;
        PersonInformation currentSystem;

        bool state_inited = false;
        bool relationship_inited = false;
        bool personal_inited = false;
        bool biographiess_inited = false;
        bool feature_inited = false;

        /// <summary>伤病一栏在 prefab 里的原色（健康时要还原回来，不能写死成白色）</summary>
        Color injuryLabelColor = Color.clear;
        bool injuryLabelColorCached = false;

        public int showTab = 0;
        public Button item_btn;

        protected override void Awake()
        {
            featureObjectPool = new CreatePool<UITextField>(featureLabel);
        }

        public override void OnOpen(params object[] objects)
        {
            showTab = 0;
            currentSystem = objects[0] as PersonInformation;
            Target = currentSystem.Target;
            uIObjectList.Init(currentSystem.all_objects, PersonSortFunction.SortByName, OnObjectSelected);
            uIObjectList.SelectDefaultObject(Target);
            windiwTitle.text = currentSystem.Name;
            tabs[0].isOn = true;
            RectTransform labRect = descLabel.label.GetComponent<RectTransform>();
            Vector2 aPos = labRect.anchoredPosition;
            aPos.y = 0;
            labRect.anchoredPosition = aPos;
            Show(Target);
        }

        void OnObjectSelected(int index)
        {
            Show(currentSystem.all_objects[index] as Person);
        }

        /// <summary>
        /// 窗口刷新 - 子窗口(武将编辑等)返回后重新读取并显示当前武将的数据
        /// </summary>
        public override void OnRefresh()
        {
            if (Target != null)
            {
                Show(Target);
            }
        }

        public void Show(Person person)
        {
            state_inited = false;
            relationship_inited = false;
            personal_inited = false;
            biographiess_inited = false;
            feature_inited = false;
            Target = person;
            nameLabel.text = person.Name;
            personItems.SetPerson(person, 1);
            statusItem.SetPerson(person);
            switch (showTab)
            {
                case 0:
                    UpdateStateContent();
                    break;
                case 1:
                    UpdatePersonalContent();
                    break;
                case 2:
                    UpdateRelationshipContent();
                    break;
                case 3:
                    UpdateBiographiesContent();
                    break;
                case 4:
                    UpdateFeatureContent();
                    break;
            }
        }

        void UpdateStateContent()
        {
            if (state_inited) return;
            state_inited = true;
            bool hideRealtime = !FogIntel.CanSeePersonRealtime(Target);
            forceNameLabel.text = PersonSortFunction.SortByBelongForce.GetValueStr(Target);
            corpsNameLabel.text = hideRealtime ? FogIntel.Unknown : PersonSortFunction.SortByBelongCorps.GetValueStr(Target);
            belongCityLabel.text = hideRealtime ? FogIntel.Unknown : PersonSortFunction.SortByBelongCity.GetValueStr(Target);
            whereLabel.text = hideRealtime ? FogIntel.Unknown : PersonSortFunction.SortByCurrentCity.GetValueStr(Target);
            stateLabel.text = hideRealtime ? FogIntel.Unknown : PersonSortFunction.SortByState.GetValueStr(Target);
            loyaltyLabel.text = hideRealtime ? FogIntel.Unknown : PersonSortFunction.SortByLoyalty.GetValueStr(Target);
            meritLabel.text = PersonSortFunction.SortByMerit.GetValueStr(Target);
            officialLabel.text = PersonSortFunction.SortByOfficial.GetValueStr(Target);
            troopsLimitLabel.text = PersonSortFunction.SortByTroopsLimit.GetValueStr(Target);
            costLabel.text = hideRealtime ? FogIntel.Unknown : PersonSortFunction.SortByBelongCity.GetValueStr(Target);
            missionLabel.text = hideRealtime ? FogIntel.Unknown : PersonSortFunction.SortByMissionType.GetValueStr(Target);
            missionTargetLabel.text = hideRealtime ? FogIntel.Unknown : PersonSortFunction.SortByMissionTarget.GetValueStr(Target);
            // 在途武将显示剩余天数（按当前图距现算），无任务时为 "—"
            dayLabel.text = hideRealtime ? FogIntel.Unknown : PersonSortFunction.SortByRemainDays.GetValueStr(Target);
            actionoverLabel.text = hideRealtime ? FogIntel.Unknown : PersonSortFunction.SortByAction.GetValueStr(Target);
            levelLabel.text = PersonSortFunction.SortByLevel.GetValueStr(Target);
            expLabel.text = PersonSortFunction.SortByExp.GetValueStr(Target);
        }

        void UpdatePersonalContent()
        {
            if (personal_inited) return;
            personal_inited = true;

            personalityLabel.text = PersonSortFunction.SortByPersonality.GetValueStr(Target);
            ageLabel.text = PersonSortFunction.SortByAge.GetValueStr(Target);
            injuryyLabel.text = PersonSortFunction.SortByInjury.GetValueStr(Target);
            ApplyInjuryColor();
            itemCountLabel.text = "0";// PersonSortFunction.SortByPersonality.GetValueStr(Target);
            staminaLabel.text = PersonSortFunction.SortByStamina.GetValueStr(Target);
            sexLabel.text = PersonSortFunction.SortBySex.GetValueStr(Target);

            int index = 0;
            troopTypeLvLabel[index++].SetTitle(PersonSortFunction.SortBySpearLv.GetValueStr(Target));
            troopTypeLvLabel[index++].SetTitle(PersonSortFunction.SortByHalberdLv.GetValueStr(Target));
            troopTypeLvLabel[index++].SetTitle(PersonSortFunction.SortByCrossbowLv.GetValueStr(Target));
            troopTypeLvLabel[index++].SetTitle(PersonSortFunction.SortByRideLv.GetValueStr(Target));
            troopTypeLvLabel[index++].SetTitle(PersonSortFunction.SortByWaterLv.GetValueStr(Target));
            troopTypeLvLabel[index++].SetTitle(PersonSortFunction.SortByMachineLv.GetValueStr(Target));

            index = 0;
            troopTypeLvLabel[index++].text = PersonSortFunction.SortBySpearLv.name;
            troopTypeLvLabel[index++].text = PersonSortFunction.SortByHalberdLv.name;
            troopTypeLvLabel[index++].text = PersonSortFunction.SortByCrossbowLv.name;
            troopTypeLvLabel[index++].text = PersonSortFunction.SortByRideLv.name;
            troopTypeLvLabel[index++].text = PersonSortFunction.SortByWaterLv.name;
            troopTypeLvLabel[index++].text = PersonSortFunction.SortByMachineLv.name;

            // 适应力经验条：与上面的等级标签一一对应，显示当前等级到下一等级的进度
            PersonAbilityValue[] abilityLv = {
                Target.spearLv, Target.halberdLv, Target.crossbowLv,
                Target.rideLv, Target.waterLv, Target.machineLv,
            };
            for (int i = 0; i < troopTypeLvExpProgress.Length && i < abilityLv.Length; i++)
            {
                if (troopTypeLvExpProgress[i] != null)
                    troopTypeLvExpProgress[i].fillAmount = abilityLv[i].ExpProgress;
            }

            //featureLabel.text = PersonSortFunction.SortByFeatureList.GetValueStr(Target);
            //featureDescLabel.text = PersonSortFunction.SortByFeatureDesc.GetValueStr(Target);
        }

        /// <summary>
        /// 伤病一栏的配色：受伤（injury 1~3）时标红，健康时用 prefab 原色。
        ///
        /// 单挑结算会把负伤写进 person.injury，而伤会一直留着（目前没有恢复机制），
        /// 单挑武将条上"带伤武将名字变红"就靠这一栏给玩家一个出处，
        /// 否则看起来像是没受伤也乱标红。
        /// </summary>
        void ApplyInjuryColor()
        {
            if (injuryyLabel == null || injuryyLabel.label == null) return;

            if (!injuryLabelColorCached)
            {
                injuryLabelColor = injuryyLabel.label.color;
                injuryLabelColorCached = true;
            }

            bool injured = Target != null && Target.injury > 0;
            injuryyLabel.SetColor(injured ? PersonSortFunction.InjuredTint : injuryLabelColor);
        }

        void UpdateFeatureContent()
        {
            if (feature_inited) return;
            feature_inited = true;

            featureObjectPool.Reset();
            if (!Target.HasAnyFeature)
                return;

            // ① 自带：只展示**生效**的特技（超出剧本 maxActiveFeatureCount 的部分处于休眠状态，
            //    既不计入战斗/内政，也不应该在详情里显示成"已拥有"）
            if (Target.FeatureList != null)
            {
                int activeCount = Target.ActiveFeatureCount;
                for (int i = 0; i < activeCount; i++)
                {
                    // 名额内的槽位一律展示：未解锁的置灰并显示解锁条件，
                    // 让玩家知道"这个特技现在存在但还没生效"，而不是干脆看不到。
                    AddFeatureItem(Target.FeatureList[i], Target.IsFeatureSlotUnlocked(i), Target.GetFeatureUnlockDesc(i));
                }
            }

            // ② 额外附加（装备 / 官职）：不占名额，全量展示
            if (Target.extra_feature_list != null)
            {
                for (int i = 0; i < Target.extra_feature_list.Count; i++)
                    AddFeatureItem(Target.extra_feature_list[i]);
            }
        }

        /// <summary>
        /// 在特技栏追加一条特技显示。
        /// </summary>
        /// <param name="feature">特技，可为 null</param>
        /// <param name="feature">特技，可为 null</param>
        /// <param name="unlocked">该特技所在槽位是否已解锁；未解锁时置灰并显示解锁条件</param>
        /// <param name="unlockDesc">解锁条件说明，可为空</param>
        void AddFeatureItem(Feature feature, bool unlocked = true, string unlockDesc = null)
        {
            if (feature == null) return;

            UITextField uITextField = featureObjectPool.Create();
            if (uITextField != null)
            {
                string featureName = feature.Name;
                if (unlocked)
                {
                    uITextField.text = featureName;
                    uITextField.SetTitle(feature.desc);
                }
                else
                {
                    // 【置灰方式】只用富文本，不动 label.color ——
                    // 条目来自对象池，改颜色会在复用时残留给已解锁的特技。
                    // Feature.Name 对"无 actionEntities 的特技"本来就带 <color=#6D6D6D>，
                    // 这里先判断避免嵌套标签（嵌套 <color> 在 Unity 富文本里显示异常）。
                    uITextField.text = !string.IsNullOrEmpty(featureName) && featureName.Contains("<color=")
                        ? featureName
                        : $"<color=#6D6D6D>{featureName}</color>";

                    string tip = string.IsNullOrEmpty(unlockDesc) ? "未解锁" : unlockDesc;
                    uITextField.SetTitle($"<color=#6D6D6D>{tip}（未解锁）</color>");
                }

                uITextField.transform.SetAsLastSibling();
            }
        }

        void UpdateRelationshipContent()
        {
            if (relationship_inited) return;
            relationship_inited = true;

            fatherLabel.text = PersonSortFunction.SortByFather.GetValueStr(Target);
            motherLabel.text = PersonSortFunction.SortByMother.GetValueStr(Target);
            if (Target.SpouseList != null)
                spousePersonItem.SetPerson(Target.SpouseList.Count > 0 ? Target.SpouseList[0] : null);
            else
                spousePersonItem.SetPerson(null);
            for (int i = 0; i < brotherPersonItem.Length; i++)
            {
                if (Target.BrotherList == null)
                    brotherPersonItem[i].SetPerson(null);
                else
                    brotherPersonItem[i].SetPerson(i < Target.BrotherList.Count ? Target.BrotherList[i] : null);
            }
        }

        void UpdateBiographiesContent()
        {
            if (biographiess_inited) return;
            biographiess_inited = true;
            descLabel.text = PersonSortFunction.SortByDescription.GetValueStr(Target);
        }

        public void OnCancel()
        {
            currentSystem.Back();
        }

        public void OnStateTab(bool b)
        {
            if (b)
            {
                showTab = 0;
                UpdateStateContent();
            }
        }

        public void OnPersonalTab(bool b)
        {
            if (b)
            {
                showTab = 1;
                UpdatePersonalContent();
            }
        }

        public void OnFeatrueTab(bool b)
        {
            if (b)
            {
                showTab = 4;
                UpdateFeatureContent();
            }
        }

        public void OnRelationshipTab(bool b)
        {
            if (b)
            {
                showTab = 2;
                UpdateRelationshipContent();
            }
        }

        public void OnBiographiesTab(bool b)
        {
            if (b)
            {
                showTab = 3;
                UpdateBiographiesContent();
            }
        }
        public void OnItemButton()
        {

        }

        public void OnEditButton()
        {
            GameSystem.GetSystem<PersonEdit>().Start(Target);
        }
    }
}
