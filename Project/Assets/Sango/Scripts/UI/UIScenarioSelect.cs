using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

using Sango.Core;
using System;

namespace Sango.UI
{
    /// <summary>
    /// 剧本选择界面
    /// </summary>
    public partial class UIScenarioSelect : UGUIWindow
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

        ScenarioEdit manager;
        string defaultHint;
        Text heading, instruction;
        string originalHeading, originalInstruction;
        readonly List<Toggle> lockedTabs = new List<Toggle>(2);

        public override void OnOpen() => Begin(ShortScenario.all_scenario_info_list, 1, null);

        public override void OnOpen(params object[] objects)
        {
            if (objects == null || objects.Length == 0) { OnOpen(); return; }
            int type = objects.Length > 1 && objects[1] is int value ? value : 0;
            Begin(objects[0] as List<ShortScenario>, type, objects.Length > 2 ? objects[2] as ScenarioEdit : null,
                objects.Length > 3 && objects[3] is true);
        }

        bool studioListing;
        int visibleType;
        void Begin(List<ShortScenario> source, int type, ScenarioEdit edit, bool libraryMode = false)
        {
            ResetSession();
            studioListing = libraryMode;
            if (Application.isMobilePlatform && sureButton && sureButton.TryGetComponent<Button>(out var confirm))
                EditorMobileLayout.Expand(confirm.targetGraphic, 3, 6);
            CreatePool ??= new CreatePool<UIScenarioItem>(uIScenarioItem);
            if (infoText) defaultHint ??= infoText.text;
            all_scenario_list = source;
            manager = edit;
            if (manager != null)
            {
                type = 2;
                ShowEditorLabels(false);
            }

            // 三个页签由同一 ToggleGroup 驱动。仅「加载自建剧本」限制切换，新建模板仍可自由选择。
            if (firstToggle) firstToggle.SetIsOnWithoutNotify(type == 1);
            if (customToggle) customToggle.SetIsOnWithoutNotify(type == 2);
            var group = customToggle ? customToggle.group : null;
            if (group && (manager != null || type == 0))
            {
                foreach (var tab in group.GetComponentsInChildren<Toggle>(true))
                {
                    if (tab.group != group || tab == customToggle) continue;
                    if (type == 0 && tab != firstToggle) tab.SetIsOnWithoutNotify(true);
                    if (manager == null || !tab.interactable) continue;
                    lockedTabs.Add(tab);
                    tab.interactable = false;
                }
            }
            ShowScenarioByType(type);
        }

        // 与新游戏共用窗口。关闭后恢复窗口原有文案，兼容模组替换的标题和提示。
        internal void ShowEditorLabels(bool fromTemplate)
        {
            if (!heading) heading = transform.Find("menu_frame/rt/title")?.GetComponent<Text>();
            if (!instruction) instruction = transform.Find("menu_frame/bc/title")?.GetComponent<Text>();
            if (heading)
            {
                originalHeading = heading.text;
                heading.text = fromTemplate ? "选择剧本原型" : "管理自建剧本";
            }
            if (instruction)
            {
                originalInstruction = instruction.text;
                instruction.text = fromTemplate ? "选择原型，保存时创建副本" : "选择剧本修改，或点击删除";
            }
        }

        public override void OnClose()
        {
            Clear();
            base.OnClose();
        }

        public void Clear()
        {
            ResetSession();
            ResetRows();
        }

        void ResetSession()
        {
            CloseLibrary();
            studioListing = false;
            if (heading && originalHeading != null) heading.text = originalHeading;
            if (instruction && originalInstruction != null) instruction.text = originalInstruction;
            originalHeading = originalInstruction = null;
            OnNextAction = null;
            OnReturnAction = null;
            manager = null;
            all_scenario_list = null;
            foreach (var tab in lockedTabs) if (tab) tab.interactable = true;
            lockedTabs.Clear();
        }

        void ResetRows()
        {
            foreach (var item in selectedItems) item.Unbind();
            selectedItems.Clear();
            CreatePool?.Reset();
            show_scenario_list.Clear();
            curSelectIndex = -1;
            ClearPreview();
        }

        void ClearPreview()
        {
            if (scenarioInfoText) scenarioInfoText.text = "";
            if (scenarioDescText) scenarioDescText.text = "";
            if (scenarioPosterImg) scenarioPosterImg.texture = null;
            if (mapBoundsImg)
            {
                mapBoundsImg.texture = null;
                mapBoundsImg.enabled = false;
            }
            if (mapBounds) mapBounds.anchoredPosition = Vector2.zero;
            if (mapScaleSlider)
            {
                mapScaleSlider.SetValueWithoutNotify(0);
                mapScaleSlider.interactable = false;
            }
            foreach (var city in cityList)
            {
                if (!city.activeSelf) continue;
                if (city.TryGetComponent<UIMapCitySelectItem>(out var marker)) marker.shortCity = null;
                city.SetActive(false);
            }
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
            if ((uint)curSelectIndex < selectedItems.Count && curSelectIndex != index)
                selectedItems[curSelectIndex].SetSelected(false);
            if ((uint)index < selectedItems.Count) selectedItems[index].SetSelected(true);
            ShowScenario(index);
        }

        public void ShowScenario(int index)
        {
            if ((uint)index >= show_scenario_list.Count) index = -1;
            if (index == curSelectIndex) return;

            curSelectIndex = index;
            ClearPreview();
            if (index < 0) return;
            var scenario = show_scenario_list[index];
            scenario.LoadContent();
            if (scenario.loadFailed || scenario.Info == null || scenario.Map == null)
            {
                scenarioDescText.text = scenario.loadFailed ? "剧本文件损坏，无法预览" : "剧本数据不完整，无法预览";
                return;
            }

            mapBoundsImg.texture = Render.MapRender.LoadBoundTex(scenario.Map.WorkContent);
            mapBoundsImg.enabled = true;
            scenarioInfoText.text = scenario.GetDateName();
            scenarioDescText.text = LimitDescription(scenario.Info.description);
            mapScaleSlider.interactable = true;
            UpdateMap(scenario, 0);
        }

        public void OnMapScale(float scale)
        {
            // 页签切换、删除或首次打开后可能尚未选中剧本。
            if ((uint)curSelectIndex >= show_scenario_list.Count) return;

            UpdateMap(show_scenario_list[curSelectIndex], scale);
        }

        public void UpdateMap(ShortScenario scenario, float scale)
        {
            // 【判空】悬停预览的剧本可能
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
            var back = OnReturnAction;
            Window.Instance.Close("window_scenario_select");
            if (back != null) back();
            else Window.Instance.Open("window_start");
        }

        void ShowScenarioByType(int type)
        {
            visibleType = type;
            ResetRows();
            if (all_scenario_list != null)
            {
                foreach (var scenario in all_scenario_list)
                {
                    if (scenario?.Info == null) continue;
                    if (manager != null ? manager.CanDeleteScenario(scenario) : scenario.Info.type == type)
                        show_scenario_list.Add(scenario);
                }
            }

            bool manage = manager != null;
            int count = show_scenario_list.Count;
            if (infoText)
            {
                infoText.text = manage ? "暂无自建剧本\n请先新建并保存剧本" : defaultHint;
                infoText.enabled = manage ? count == 0 : count == 1;
            }
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
            sureButton.SetActive(false);
#else
            sureButton.SetActive(count > 0);
#endif
            // The workshop binds its own seven visible rows. Defer the map and city pool until Preview.
            if (studioListing) return;
            for (int i = 0; i < count; i++)
            {
                var scenario = show_scenario_list[i];
                var item = CreatePool.Create();
                item.transform.SetAsLastSibling();
                item.Bind(this, i, manage);
                string title = scenario.GetIDName();
                item.SetName(manage ? PromptText(title, 26) : title).SetSelected(false);
                item.SetModName(manage ? "" : scenario.ModName ?? "");
                selectedItems.Add(item);
            }
#if !UNITY_EDITOR && !UNITY_STANDALONE_WIN
            if (count > 0) OnSelectScenario(0);
#endif
        }

        bool CurrentItem(UIScenarioItem item) =>
            (uint)item.targetIndex < selectedItems.Count && selectedItems[item.targetIndex] == item;

        internal void PreviewItem(UIScenarioItem item)
        {
            if (CurrentItem(item)) ShowScenario(item.targetIndex);
        }

        internal void ChooseItem(UIScenarioItem item)
        {
            if (!CurrentItem(item)) return;
            OnSelectScenario(item.targetIndex);
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
            OnNext();
#endif
        }

        internal void RequestDelete(UIScenarioItem item)
        {
            if (CurrentItem(item)) RequestDeleteAt(item.targetIndex);
        }

        void RequestDeleteAt(int index)
        {
            if (manager == null || !IsOpen || (uint)index >= show_scenario_list.Count ||
                ScenarioTestMode.ShouldAutoConfirmDialog || GameDialog.Instance.HasCurrent) return;
            var scenario = show_scenario_list[index];
            var session = new OpenSession(this);
            var edit = manager;
            string title = PromptText(scenario.Info?.name ?? scenario.Name ?? "", 13);
            string file = PromptText(System.IO.Path.GetFileName(scenario.FilePath), 23);
            GameDialog.Instance.Open(GameDialog.DialogStyle.Normal,
                $"确定删除自建剧本「{title}」？\n{file}\n可从回收目录 CustomEdit/ScenarioTrash 恢复。",
                () => ConfirmDelete(session, edit, scenario), (Action)null);
        }

        // 确认框保留文件名和恢复说明的空间，避免名称中的换行或富文本干扰提示。
        static string PromptText(string value, int limit)
        {
            if (value.Length > limit) value = value.Substring(0, limit) + "…";
            return value.Replace('<', '＜').Replace('>', '＞').Replace('\n', ' ').Replace('\r', ' ');
        }

        // 确认可能在窗口关闭、复用或列表刷新之后才返回。不能用原行下标删除另一个剧本。
        void ConfirmDelete(OpenSession session, ScenarioEdit edit, ShortScenario scenario)
        {
            if (!session.IsOpen || manager != edit || edit == null || ScenarioTestMode.ShouldAutoConfirmDialog ||
                !show_scenario_list.Contains(scenario)) return;
            if (!edit.TryDeleteScenario(scenario, out string error))
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.ClickSay, error ?? "删除剧本失败", null);
                return;
            }
            all_scenario_list = ShortScenario.all_scenario_info_list;
            ShowScenarioByType(2);
            library?.Filter();
        }

        public void OnToggleScenarioType(bool index) => SwitchTab(index, 1);
        public void OnToggleScenarioTypePlayer(bool index) => SwitchTab(index, 0);
        public void OnToggleScenarioTypeCustom(bool index) => SwitchTab(index, 2);

        void SwitchTab(bool active, int type)
        {
            if (active && manager == null && all_scenario_list != null) ShowScenarioByType(type);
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

            ShortScenario scenario = show_scenario_list[curSelectIndex];
            if (OnNextAction != null)
            {
                var next = OnNextAction;
                Window.Instance.Close("window_scenario_select");
                next(scenario);
                return;
            }
            else
            {
                if (manager != null) return;
                ShortScenario.CurSelected = scenario;
                // 再把 .s11 的数值覆盖进去。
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
    }
}
