using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

using Sango.Core;
using System;

namespace Sango.UI
{
    /// <summary>
    /// 剧本选择界面
    /// </summary>
    public class UIScenarioSelect : UGUIWindow
    {
        public int curSelectIndex;
        public UIScenarioItem uIScenarioItem;
        public Text scenarioDescText;
        public Text scenarioInfoText;
        public RawImage scenarioPosterImg;
        public Text infoText;
        public RawImage mapBoundsImg;
        public Slider mapScaleSlider;
        public int mapDefaultSize = 256;
        public int boundsSize = 448;
        public float mapScale = 1;

        List<UIScenarioItem> selectedItems = new List<UIScenarioItem>();

        public GameObject cityObject;
        public RectTransform mapBounds;
        List<GameObject> cityList = new List<GameObject>();

        List<ShortScenario> all_scenario_list;
        List<ShortScenario> show_scenario_list = new List<ShortScenario>();
        CreatePool<UIScenarioItem> CreatePool;

        public GameObject sureButton;
        public Toggle firstToggle;
        public Toggle customToggle;
        public Action OnReturnAction;
        public Action<ShortScenario> OnNextAction;

        protected override void Awake()
        {
            base.Awake();
            CreatePool = new CreatePool<UIScenarioItem>(uIScenarioItem);
        }

        public override void OnOpen()
        {
            all_scenario_list = ShortScenario.all_scenario_info_list;
            firstToggle?.SetIsOnWithoutNotify(true);
            customToggle?.SetIsOnWithoutNotify(false);
            ShowScenarioByType(1);
        }

        public override void OnOpen(params object[] objects)
        {
            all_scenario_list = objects[0] as List<ShortScenario>;
            int showType = 0;
            if(objects.Length > 1)
            {
                showType = (int)objects[1];
            }
            firstToggle?.SetIsOnWithoutNotify(false); 
            customToggle?.SetIsOnWithoutNotify(true);
            ShowScenarioByType(showType);
        }

        public void Clear()
        {

        }

        /// <summary>
        /// UGUI 单个 Text 的顶点数超过 65000 会抛
        /// "ArgumentException: Mesh can not have more than 65000 vertices"。
        /// 剧本简介由玩家 / Mod 任意填写，是最容易超长的文本，展示前必须截断。
        /// 6000 字符 ≈ 24000 顶点，仍有足够余量。
        /// </summary>
        static string LimitDescription(string text)
        {
            const int maxLength = 6000;
            if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
                return text;
            return text.Substring(0, maxLength) + "\n…（内容过长，已截断）";
        }

        public void OnSelectScenario(int index)
        {
            if (curSelectIndex != index)
            {
                if (curSelectIndex >= 0 && curSelectIndex < selectedItems.Count)
                    selectedItems[curSelectIndex].SetSelected(false);
            }
            if (index < selectedItems.Count)
                selectedItems[index].SetSelected(true);
            ShowScenario(index);
        }

        public void ShowScenario(int index)
        {
            if (index == curSelectIndex)
                return;

            // 列表可能被 ShowScenarioByType 换短（切换剧本类型标签），越界时降级为"未选中"，
            // 否则下面的 show_scenario_list[curSelectIndex] 会抛 ArgumentOutOfRangeException
            if (show_scenario_list == null || index >= show_scenario_list.Count)
                index = -1;

            curSelectIndex = index;
            if (index < 0)
            {
                scenarioInfoText.text = "";
                scenarioDescText.text = "";
                for (int j = 0; j < cityList.Count; j++)
                {
                    cityList[j].SetActive(false);
                }
                return;
            }

            if (show_scenario_list.Count == 0)
                return;

            ShortScenario scenario = show_scenario_list[curSelectIndex];
            scenario.LoadContent();
            if (scenario.loadFailed)
            {
                scenarioInfoText.text = "";
                scenarioDescText.text = "剧本文件损坏，无法预览";
                for (int j = 0; j < cityList.Count; j++)
                    cityList[j].SetActive(false);
                return;
            }
            ScenarioInfo scenarioInfo = scenario.Info;
            if (scenarioInfo == null || scenario.Map == null)
            {
                // 剧本缺少 Info / Map 段时不能继续取子属性，按不可预览处理
                scenarioInfoText.text = "";
                scenarioDescText.text = "剧本数据不完整，无法预览";
                for (int j = 0; j < cityList.Count; j++)
                    cityList[j].SetActive(false);
                return;
            }

            mapBoundsImg.texture = Render.MapRender.LoadBoundTex(scenario.Map.WorkContent);

            scenarioInfoText.text = scenario.GetDateName();
            scenarioDescText.text = LimitDescription(scenarioInfo.description);
            //int i = 0;
            //foreach (ShortCity city in scenario.citySet)
            //{
            //    if (city == null) continue;
            //    if (!city.IsCity()) continue;
            //    if (city.Id == 0) continue;

            //    GameObject cityObj;
            //    if (i >= cityList.Count)
            //    {
            //        cityObj = GameObject.Instantiate(cityObject, cityObject.transform.parent);
            //        cityList.Add(cityObj);
            //        cityObj.name = city.Id.ToString();
            //    }
            //    else
            //    {
            //        cityObj = cityList[i];
            //        cityObj.name = city.Id.ToString();
            //    }

            //    i++;
            //    RectTransform rectTransform = cityObj.GetComponent<RectTransform>();
            //    float x = city.x * mapBounds.sizeDelta.x / scenario.Map.Width - mapBounds.sizeDelta.x / 2;
            //    float y = mapBounds.sizeDelta.y / 2 - city.y * mapBounds.sizeDelta.y / scenario.Map.Height;
            //    rectTransform.anchoredPosition = new Vector2((int)(x + 0.5f), (int)(y + 0.5f));

            //    Image bgImg = cityObj.transform.GetChild(0).GetComponent<Image>();
            //    if (city.BelongForceId > 0 && scenario.forceSet[city.BelongForceId] != null)
            //    {
            //        ShortForce shortForce = scenario.forceSet[city.BelongForceId];
            //        Flag flag = scenario.CommonData.Flags[shortForce.Flag];
            //        bgImg.color = flag.color;
            //    }
            //    else
            //    {
            //        bgImg.color = Color.white;
            //    }

            //    cityObj.SetActive(true);
            //}

            for (int j = 0; j < cityList.Count; j++)
            {
                cityList[j].SetActive(false);
            }
            mapScaleSlider.SetValueWithoutNotify(0);
            UpdateMap(scenario, 0);
        }

        public void OnMapScale(float scale)
        {
            // 【下标保护】curSelectIndex 并不保证有效：
            //   · PC 平台上 ShowScenarioByType 会把它置成 -1（UIScenarioSelect.cs:289），
            //     表示"玩家还没点选剧本"，此时界面已经可见；
            //   · 过滤后列表可能为空（某个类型一个剧本都没有）；
            //   · 极端情况下索引可能大于列表长度。
            // 缩放滑条在没选中剧本时依然可以拖动，直接按下标取就会抛
            // ArgumentOutOfRangeException（实战崩在拖动地图缩放条）。
            // 没有可绘制的剧本时直接忽略本次缩放，等玩家选中剧本后再生效。
            if (show_scenario_list == null || show_scenario_list.Count == 0)
                return;
            if (curSelectIndex < 0 || curSelectIndex >= show_scenario_list.Count)
                return;

            UpdateMap(show_scenario_list[curSelectIndex], scale);
        }

        public void UpdateMap(ShortScenario scenario, float scale)
        {
            // 【判空】Update 每帧会按鼠标悬停项调用本方法，而列表项对应的剧本可能
            // 尚未加载完成 / 加载失败（Map 为空）。此时直接取 scenario.Map.Width
            // 会抛 NullReferenceException（实战崩栈：OnMapScale → UpdateMap）。
            if (scenario == null || scenario.Map == null)
                return;
            if (mapBounds == null) return;

            int mapW = scenario.Map.Width;
            int mapH = scenario.Map.Height;
            if (mapW <= 0 || mapH <= 0)
                return;

            //int minSize = Math.Min(mapW, mapH);
            int maxSize = Math.Max(mapW, mapH);
            int boundsW = boundsSize * mapW / maxSize;
            int boundsH = boundsSize * mapH / maxSize;

            float targetW = Mathf.LerpUnclamped(boundsW, boundsW * 10, scale);
            float targetH = Mathf.LerpUnclamped(boundsH, boundsH * 10, scale);

            // 【缩放保位】地图框(mapBounds)的轴心与锚点都在中心, 其 anchoredPosition 即"内容中心"相对
            // "视口(map 地图框)中心"的偏移量。缩放时若只改尺寸而保留偏移量, 视口中心对应的地图点会跑掉,
            // 视觉上地图就会跳动。这里先记录缩放前的尺寸与偏移, 反推出视口中心当前对应的那个地图点,
            // 缩放后再把该地图点重新摆回视口中心, 从而保证缩放前后画面位置在视觉上保持不变
            Vector2 oldSize = mapBounds.sizeDelta;
            Vector2 oldPos = mapBounds.anchoredPosition;

            mapBounds.sizeDelta = new Vector2(targetW, targetH);

            if (oldSize.x > 0.001f && oldSize.y > 0.001f)
            {
                // 视口中心对应的地图点(归一化坐标, 取值 0~1, x 自左向右, y 自下向上)
                float centerU = 0.5f - oldPos.x / oldSize.x;
                float centerV = 0.5f - oldPos.y / oldSize.y;
                // 缩放后让同一个地图点依旧落在视口中心
                mapBounds.anchoredPosition = new Vector2((0.5f - centerU) * targetW, (0.5f - centerV) * targetH);
            }

            int i = 0;
            foreach (ShortCity city in scenario.citySet)
            {
                if (city == null) continue;
                if (!city.IsCity()) continue;
                if (city.Id == 0) continue;
                GameObject cityObj;
                if (i >= cityList.Count)
                {
                    cityObj = GameObject.Instantiate(cityObject, cityObject.transform.parent);
                    cityList.Add(cityObj);
                    cityObj.name = city.Id.ToString();
                }
                else
                {
                    cityObj = cityList[i];
                    cityObj.name = city.Id.ToString();
                }

                if (city.BuildingType == 1)
                    cityObj.transform.localScale = Vector3.one;
                else
                    cityObj.transform.localScale = Vector3.one * 0.75f;

                i++;
                UIMapCitySelectItem toggle = cityObj.GetComponent<UIMapCitySelectItem>();
                if (toggle != null)
                {
                    toggle.shortCity = city;
                    // 同 UpdateMap 的下标风险：势力 Id / 旗号 Id 可能越界或对象缺失，
                    // 统一走 Get() 判空，缺失时按"无主城池"置灰处理
                    ShortForce shortForce = (scenario.forceSet != null && scenario.forceSet.objects != null && city.BelongForceId > 0)
                        ? scenario.forceSet.Get(city.BelongForceId) : null;
                    if (shortForce == null)
                    {
                        toggle.SetSelected(false).SetInavtive(true).SetColor(Color.white);
                    }
                    else
                    {
                        Flag flag = (scenario.CommonData != null && scenario.CommonData.Flags != null && shortForce.Flag > 0)
                            ? scenario.CommonData.Flags.Get(shortForce.Flag) : null;
                        toggle.SetSelected(false).SetInavtive(true).SetColor(flag != null ? flag.color : Color.white);
                    }
                    toggle.ShowName(city.Name);
                }

                RectTransform rectTransform = cityObj.GetComponent<RectTransform>();
                float x = city.x * mapBounds.sizeDelta.x / scenario.Map.Width - mapBounds.sizeDelta.x / 2;
                float y = mapBounds.sizeDelta.y / 2 - city.y * mapBounds.sizeDelta.y / scenario.Map.Height;
                rectTransform.anchoredPosition = new Vector2(x, y);

                cityObj.SetActive(true);
            }
        }

        public void OnReturn()
        {
            GameMedia.Instance.PlayCancelSfx();
            Clear();
            if (OnReturnAction != null)
            {
                OnReturnAction.Invoke();
                OnReturnAction = null;
            }
            else
            {
                Window.Instance.Open("window_start");
            }
            Window.Instance.Close("window_scenario_select");
        }

        void ShowScenarioByType(int type)
        {
            show_scenario_list.Clear();

            for (int i = 0; i < all_scenario_list.Count; i++)
            {
                ShortScenario shortScenario = all_scenario_list[i];
                if (type == shortScenario.Info.type)
                    show_scenario_list.Add(shortScenario);
            }
           // show_scenario_list.Sort((a, b) =>
           //{
           //    if (a.Info.year == b.Info.year)
           //    {
           //        return a.Info.month.CompareTo(b.Info.month);
           //    }
           //    else
           //        return a.Info.year.CompareTo(b.Info.year);

           // });
            infoText.enabled = show_scenario_list.Count == 1;
            curSelectIndex = -1;
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
            sureButton.SetActive(false);
#else
            sureButton.SetActive(true);
#endif
            selectedItems.Clear();
            CreatePool.Reset();
            int count = show_scenario_list.Count;
            for (int i = 0; i < count; i++)
            {
                ShortScenario scenario = show_scenario_list[i];
                UIScenarioItem item = CreatePool.Create();
                item.transform.SetAsLastSibling();
                item.gameObject.SetActive(true);
                int selIndex = i;
                item.targetIndex = selIndex;
                item.SetName(scenario.GetIDName()).SetSelected(i == curSelectIndex);
                selectedItems.Add(item);
                if (!string.IsNullOrEmpty(scenario.ModName))
                    item.SetModName(scenario.ModName);
                else
                    item.SetModName("");

#if UNITY_EDITOR || UNITY_STANDALONE_WIN
                // PC 上点条目 = 选中并进入。必须先把自己这一项写进 curSelectIndex：
                // 否则 OnNext 读到的要么是 ShowScenarioByType 刚置的 -1（点了没反应），
                // 要么是切换标签前遗留的旧下标（列表换短后直接越界崩溃）。
                item.BindCall(() => { OnSelectScenario(selIndex); OnNext(); });
#else
                item.BindCall(() => { OnSelectScenario(selIndex); });
#endif
            }

#if UNITY_EDITOR || UNITY_STANDALONE_WIN
            ShowScenario(curSelectIndex);
#else
            ShowScenario(0);
#endif
        }

        public void OnToggleScenarioType(bool index)
        {
            if (index)
            {
                ShowScenarioByType(1);
            }
        }

        public void OnToggleScenarioTypePlayer(bool index)
        {
            if (index)
            {
                ShowScenarioByType(0);
            }
        }

        public void OnToggleScenarioTypeCustom(bool index)
        {
            if (index)
            {
                ShowScenarioByType(2);
            }
        }

        public void OnNext()
        {
            // 【下标保护】curSelectIndex 只判 -1 不够：
            //   · 切到"玩家剧本 / 自定义剧本"标签后过滤列表可能变短甚至为空，
            //     而点击回调仍用旧下标；
            //   · 预制体上的 curSelectIndex 可能带着 Inspector 里的序列化值进来。
            // 直接 show_scenario_list[curSelectIndex] 会抛 ArgumentOutOfRangeException
            // （实测栈：UIScenarioSelect.OnNext，点剧本条目时崩）。
            if (show_scenario_list == null || curSelectIndex < 0 || curSelectIndex >= show_scenario_list.Count)
            {
                Sango.Log.Warning($"剧本选择索引无效(curSelectIndex={curSelectIndex}, 列表长度={show_scenario_list?.Count ?? 0})，忽略本次进入");
                return;
            }
            GameMedia.Instance.PlayButtonSfx();

            Clear();
            ShortScenario scenario = show_scenario_list[curSelectIndex];
            ShortScenario.CurSelected = scenario;
            if (OnNextAction != null)
            {
                OnNextAction.Invoke(scenario);
                OnNextAction = null;
            }
            else
            {
                // 原版剧本没有 Sango 的 JSON：先用骨架 Scenario.json 加载，
                // 再把 .s11 的数值覆盖进去（CreateFromOpen311 内部完成）。
                Scenario.CurSelected = scenario.IsOpen311
                    ? Scenario.CreateFromOpen311(scenario)
                    : null;

                if (Scenario.CurSelected == null)
                {
                    scenario.LoadFullPersonContent();
                    // 【防御】武将数据损坏时 LoadFullPersonContent 会置 loadFailed（异常已内部吞掉），
                    // 这里必须中止进入剧本，否则后续会拿半成品 Scenario 继续跑。
                    if (scenario.loadFailed)
                    {
                        Sango.Log.Error($"剧本[{scenario.FilePath}]武将数据损坏，已中止进入剧本", Sango.Log.LogType.World);
                        return;
                    }

                    // 【防御】剧本列表在启动时登记，文件之后可能被删除/移动，或模组自带的
                    // Scenario 文件缺失（实战崩栈：Android 上 Mods/huaxia/Scenario/Scenario20.json
                    // 不存在 → FileNotFoundException 直接把选剧本界面打断）。
                    try
                    {
                        Scenario.CurSelected = new Scenario(scenario.FilePath);
                    }
                    catch (System.Exception e)
                    {
                        Sango.Log.Error($"剧本[{scenario.FilePath}]加载失败，已中止进入剧本：{e.Message}", Sango.Log.LogType.World);
                        Scenario.CurSelected = null;
                        return;
                    }
                }

                if (GameCustomEdit.Instance.ModScenarioAddon.PersonLibrary.Count > 0 || GameCustomEdit.Instance.SelfScenarioAddon.PersonLibrary.Count > 0)
                {
                    Window.Instance.Open("window_scenario_addon_menu", scenario);
                }
                else
                {
                    Window.Instance.Open("window_scenario_force_select", scenario);
                }
            }


            Window.Instance.Close("window_scenario_select");
        }
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
        private void Update()
        {
            for (int i = 0; i < selectedItems.Count; i++)
            {
                UIScenarioItem uIScenarioItem = selectedItems[i];
                if (RectTransformUtility.RectangleContainsScreenPoint(uIScenarioItem.root, Input.mousePosition, Game.Instance.UICamera))
                {
                    ShowScenario(uIScenarioItem.targetIndex);
                    return;
                }
            }

            //ShowScenario(-1);

        }
#endif
    }
}
