using Sango.Core;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Sango.UI
{
    /// <summary>
    /// "新建势力"二级编辑界面。
    /// 组件均在 prefab 中手动指派：
    /// 势力名称输入框、君主/本城/支配数/爵位/国号 各一个文本、势力颜色显示、头像RawImage，
    /// 以及五个按钮：作成、都市、势力颜色、爵位、初始化。
    /// </summary>
    public class UIScenarioCreateEditNewForce : UGUIWindow
    {
        // ===== 手动指派组件（从 prefab 中拖拽绑定） =====

        // 势力名称输入
        public InputField forceNameInput;
        // 君主名称文本
        public Text governorText;
        // 本城名称文本
        public Text cityText;
        // 支配数文本
        public Text cityCountText;
        // 势力颜色显示（Image）
        public Image flagColorImage;
        // 爵位名称文本
        public Text rankText;
        // 国号显示文本
        public Text nationText;
        // 君主头像（RawImage）
        public RawImage avatarImage;

        // 作成按钮
        public Button createBtn;
        // 都市按钮
        public Button cityBtn;
        // 势力颜色按钮
        public Button flagColorBtn;
        // 爵位按钮
        public Button rankBtn;
        // 初始化按钮
        public Button initBtn;
        public Button sureBtn;
        public Text unassignedNewPersonCountText;    // 未配属之新武将数量
        public Text assignedNewPersonCountText;      // 已配属之新武将数量

        // ===== 数据 =====
        UIEditWorldMap uIEditWorldMap;

        ShortScenario scenario;
        ShortScenario src_scenario;
        ScenarioCommonData commonData;
        public Action onClose;
        public GameObject hideNodeOnEditForce;

        /// <summary>
        /// 本界面持有的新势力数据，确认时保存到 addData.NewForces[slotIndex]
        /// </summary>
        ShortForce newForceData;

        bool eventsBound;

        // 默认势力名（君主姓氏 + "军"）
        string defaultForceName;
        // 默认国号
        string defaultNationName;

        /// <summary>
        /// 设置隐藏节点的显示状态
        /// </summary>
        void SetHideNodeActive(bool active)
        {
            if (hideNodeOnEditForce != null)
                hideNodeOnEditForce.SetActive(active);
        }

        public override void OnOpen(params object[] args)
        {
            base.OnOpen(args);
            SetHideNodeActive(true);
            // 解析参数
            uIEditWorldMap = GetArg<UIEditWorldMap>(args, 0);
            int editForceDataId = GetArgInt(args, 1);
            src_scenario = GetArg<ShortScenario>(args, 2);
            scenario = src_scenario.Copy();

            if (editForceDataId > 0)
            {
                newForceData = scenario.forceSet.Get(editForceDataId);
            }
            else
            {
                newForceData = new ShortForce();
                newForceData.IsAppend = true;
                newForceData.Flag = scenario.FindEmptyFlag();
                scenario.forceSet.Add(newForceData);
            }

            commonData = GetArg<ScenarioCommonData>(args, 3);
            BindButtonEvents();
            RefreshUI();
        }

        /// <summary>
        /// 从参数数组安全取值
        /// </summary>
        T GetArg<T>(object[] args, int index) where T : class
        {
            if (args != null && args.Length > index && args[index] is T t)
                return t;
            return null;
        }

        /// <summary>
        /// 从参数数组安全取整数值
        /// </summary>
        int GetArgInt(object[] args, int index)
        {
            if (args != null && args.Length > index && args[index] is int i)
                return i;
            return -1;
        }

        /// <summary>
        /// 刷新界面显示
        /// </summary>
        void RefreshUI()
        {
            // 【防御】CloseAll / 返回主菜单时，子窗口（选择城池）的 OnCloseAction 会晚于
            // 本窗口关闭触发；此时窗口已关闭、数据可能已被清理，不应再刷新。
            if (!IsOpen)
                return;
            // 【防御】窗口关闭（CloseAll / 返回主菜单）时子窗口的 OnCloseAction 可能晚于
            // 本窗口销毁，此时数据可能已被清理，或 Governor/CapitalCity 指向已不存在的对象
            // （例如选择器返回了尚未写入 scenario 的追加武将）。任何一处直接索引都会 NRE。
            if (scenario == null || newForceData == null)
                return;

            bool isValid = newForceData.Governor > 0;
            createBtn.interactable = !isValid;
            // 都市按钮
            cityBtn.interactable = isValid;
            // 势力颜色按钮
            flagColorBtn.interactable = isValid;
            // 爵位按钮
            rankBtn.interactable = isValid;
            // 初始化按钮
            initBtn.interactable = isValid;

            // 君主
            if (governorText != null)
            {
                ShortPerson governor = scenario.personSet != null
                    ? scenario.personSet.Get(newForceData.Governor)
                    : null;
                governorText.text = governor != null ? governor.Name : "-";
            }

            // 本城
            if (cityText != null)
            {
                ShortCity capital = scenario.citySet != null
                    ? scenario.citySet.Get(newForceData.CapitalCity)
                    : null;
                cityText.text = capital != null ? capital.Name : "-";
            }

            // 支配数（当前只有本城，所以为 1；后续可扩展）
            if (cityCountText != null)
            {
                int count = 0;
                if (scenario.citySet != null)
                {
                    scenario.citySet.ForEach(x =>
                    {
                        if (x != null && x.BelongForceId == newForceData.Id)
                            count++;
                    });
                }
                cityCountText.text = count.ToString();
            }

            // 势力颜色
            if (flagColorImage != null)
            {
                Flag flag = (newForceData.Flag > 0 && commonData != null && commonData.Flags != null)
                    ? commonData.Flags.Get(newForceData.Flag)
                    : null;
                flagColorImage.color = flag != null ? flag.color : Color.white;
            }

            // 爵位：显示当前设定的爵位名（TitleId<=0 视为「无」）
            if (rankText != null)
            {
                Title title = (commonData != null && newForceData.TitleId > 0) ? commonData.Titles.Get(newForceData.TitleId) : null;
                rankText.text = title != null ? title.Name : "无";
            }

            // 国号
            // 【修正】原先显示 `defaultNationName`，而该字段只声明、从未赋值 ——
            // 国号一栏恒为空。改为从 `CommonData.Nations` 按 `newForceData.Nation` 取真实数据。
            if (newForceData.Nation <= 0)
                newForceData.Nation = PickAvailableNation();

            if (nationText != null)
            {
                Nation nation = (commonData != null && commonData.Nations != null)
                    ? commonData.Nations.Get(newForceData.Nation)
                    : null;
                nationText.text = nation != null ? nation.Name : "无";
            }

            // 君主头像
            RefreshAvatar();
            sureBtn.interactable = isValid;

            // 已配属 = AssignedPersonCount，未配属 = 总数 - 已配属（对齐 UIScenarioAddonMenu 的同名统计口径）
            SetCountText(assignedNewPersonCountText, scenario.AssignedPersonCount);
            SetCountText(unassignedNewPersonCountText, scenario.AppendPersonCount - scenario.AssignedPersonCount);

        }
        void SetCountText(Text text, int count)
        {
            if (text != null)
                text.text = count.ToString();
        }

        /// <summary>
        /// 刷新君主头像
        /// </summary>
        void RefreshAvatar()
        {
            if (avatarImage == null)
                return;
            if (newForceData != null && newForceData.Governor > 0 && scenario != null && scenario.personSet != null)
            {
                ShortPerson governor = scenario.personSet.Get(newForceData.Governor);
                if (governor != null)
                {
                    Texture tex = GameRenderHelper.LoadHeadIcon(governor.headIconID);
                    if (tex != null)
                    {
                        avatarImage.texture = tex;
                        avatarImage.enabled = true;
                        return;
                    }
                }
            }
            avatarImage.enabled = false;
        }

        /// <summary>
        /// 挑一个尚未被占用的国号。
        ///
        /// 对齐 Open311 `nation_get_available_id`：从**史实国号**（`isHistorical == 1`）里
        /// 按 `fame` 从高到低取第一个未被本剧本任何势力使用的；
        /// 若史实国号用尽，再退到备用国号（儐系列），最后返回 0（未定国号）。
        /// </summary>
        /// <returns>国号 Id；找不到返回 0</returns>
        int PickAvailableNation()
        {
            if (commonData == null || commonData.Nations == null)
                return 0;

            // 已被占用的国号（含剧本原有势力与已创建的自建势力）
            HashSet<int> used = new HashSet<int>();
            ShortScenario cur = ShortScenario.CurSelected;
            if (cur != null && cur.forceSet != null)
            {
                cur.forceSet.ForEach(x =>
                {
                    if (x != null && x.Nation > 0)
                        used.Add(x.Nation);
                });
            }

            Nation best = null;
            Nation fallback = null;
            commonData.Nations.ForEach(n =>
            {
                if (n == null || used.Contains(n.Id))
                    return;

                if (n.isHistorical == 1)
                {
                    if (best == null || n.fame > best.fame)
                        best = n;
                }
                else if (n.Id >= 43)     // 备用国号（儐系列）
                {
                    if (fallback == null || n.fame > fallback.fame)
                        fallback = n;
                }
            });

            if (best != null) return best.Id;
            if (fallback != null) return fallback.Id;
            return 0;
        }

        #region 按钮事件

        void BindButtonEvents()
        {
            if (eventsBound)
                return;
            eventsBound = true;

            BindEvent(createBtn, OnCreate);
            BindEvent(cityBtn, OnSelectCity);
            BindEvent(flagColorBtn, OnSelectFlagColor);
            BindEvent(rankBtn, OnSelectRank);
            BindEvent(initBtn, OnInit);
        }

        void BindEvent(Button button, UnityAction action)
        {
            if (button != null)
                button.onClick.AddListener(action);
        }

        /// <summary>
        /// 作成：打开选君主/本城界面，由 OnCreateForce 回调完成数据保存
        /// </summary>
        void OnCreate()
        {
            Window.Instance.Open("window_scenario_edit_select_governor", scenario, newForceData, uIEditWorldMap, (Action<PersonLib, ShortCity>)OnCreateForce).
                ugui_instance.
                OnCloseAction = () =>
            {
                SetHideNodeActive(true);
            };
            SetHideNodeActive(false);


        }

        void OnCreateForce(PersonLib person, ShortCity city)
        {
            // 填充持有的 NewForceData
            newForceData.Governor = person.targetShortPersonId;
            newForceData.CapitalCity = city.Id;
            uIEditWorldMap.RefreshCity();
            hideNodeOnEditForce.SetActive(true);
            RefreshUI();
        }

        /// <summary>
        /// 都市：循环切换到下一个空白城市
        /// </summary>
        void OnSelectCity()
        {
            Window.Instance.Open("window_scenario_edit_select_city", uIEditWorldMap, scenario, newForceData).
                ugui_instance.
                OnCloseAction = () =>
                {
                    SetHideNodeActive(true);
                    RefreshUI();
                    uIEditWorldMap.RefreshCity();
                }; ;
        }

        void OnChangeCites(List<ShortCity> cityList)
        {
            uIEditWorldMap.RefreshCity();
            RefreshUI();
        }

        /// <summary>
        /// 势力颜色：循环切换到下一个可用旗帜颜色
        /// </summary>
        void OnSelectFlagColor()
        {
            Window.Instance.Open("window_flag_color_selector", scenario, newForceData, (Action<Flag>)OnChangeFlag);
        }

        void OnChangeFlag(Flag flag)
        {
            newForceData.Flag = flag.Id;
            uIEditWorldMap.RefreshCity();
            RefreshUI();
        }

        /// <summary>
        /// 爵位：循环切换到下一个爵位（按 Id 升序，覆盖「无」~「皇帝」全序列）
        /// </summary>
        void OnSelectRank()
        {
            if (commonData == null || commonData.Titles == null || commonData.Titles.objects == null)
                return;

            List<Title> titles = new List<Title>();
            foreach (var title in commonData.Titles.objects)
            {
                if (title != null)
                    titles.Add(title);
            }
            if (titles.Count == 0)
                return;

            // 按 Id 升序，保证循环切换顺序稳定
            titles.Sort((a, b) => a.Id.CompareTo(b.Id));

            int idx = titles.FindIndex(t => t.Id == newForceData.TitleId);
            idx = (idx + 1) % titles.Count;
            newForceData.TitleId = titles[idx].Id;
            RefreshUI();
        }

        /// <summary>
        /// 初始化：重置为默认值
        /// </summary>
        void OnInit()
        {
            //newForceData.Governor = 0;
            //newForceData.Flag = 0;
            //newForceData.CapitalCity = 0;

            RefreshUI();
            uIEditWorldMap.RefreshCity();
        }

        public void OnReturn()
        {
            Close();
        }

        /// <summary>
        /// 确认：关闭本窗口，回到 AddonMenu 并刷新
        /// </summary>
        public void OnConfirm()
        {
            src_scenario.citySet = scenario.citySet;
            src_scenario.forceSet = scenario.forceSet;
            src_scenario.personSet = scenario.personSet;
            Close();
        }

        #endregion

        #region 数据查询


        #endregion
    }
}
