using Sango.Core;
using Sango.Render;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
namespace Sango.UI
{
    /// <summary>
    /// 剧本势力选择界面
    /// </summary>
    public class UIScenarioForceSelect : UGUIWindow
    {
        public UITextField scenarioNameLabel;
        public UITextField[] selectedForceNameLabel;
        public Image[] selectedForceColorImg;
        public UITextField selectedForceCountLabel;

        public UITextField forceNameLabel;
        public RawImage forceHead;
        public UITextField forceCityLabel;
        public UITextField forceCityCountLabel;
        public UITextField forcePersonCountLabel;
        public UITextField forceDifficultyLabel;
        public UITextField forceGoldLabel;
        public UITextField forceFoodLabel;
        public UITextField forceTroopsLabel;
        public UITextField forceCounsellorLabel;
        public UITextField forceOfficialLabel;
        public UITextField forceFriendLabel;
        public UITextField forceEnemyLabel;

        public UITextField forceInfoLabel;

        public RectTransform mapBounds;
        public RawImage mapBounds_img;

        public Slider mapScaleSlider;
        public int mapDefaultSize = 256;
        public int boundsSize = 448;
        public float mapScale = 1;

        public Button nextBtn;
        public Button unSelectBtn;
        ShortScenario targetScenario;
        public GameObject cityObject;
        int MaxSelect = 8;
        List<GameObject> cityList = new List<GameObject>();
        List<UIMapCitySelectItem> cityToggleList = new List<UIMapCitySelectItem>();
        List<ShortForce> playerList = new List<ShortForce>();

        /// <summary>
        /// 列表展示shortForce
        /// </summary>
        public UIObjectDisplayPlane uIObjectDisplay;

        /// <summary>
        /// 地图展示对象
        /// </summary>
        public GameObject mapObject;

        /// <summary>当前是否以列表形式展示（false = 地图展示）</summary>
        bool showList;

        /// <summary>列表是否已完成初始化（列表隐藏时 rect 尺寸不可靠，延迟到真正显示时再初始化）</summary>
        bool listInited;

        /// <summary>程序化回写列表选中态时置位，避免 SetMultiSelect 的回调再次进入 OnForceMultiSelectCall</summary>
        bool syncingList;

        /// <summary>列表数据源（与 uIObjectDisplay.Objects 是同一个引用，排序后索引不会错位）</summary>
        readonly List<SangoObject> forceObjects = new List<SangoObject>();

        /// <summary>列表列定义（势力名 / 武将 / 都市 / 资金 / 粮食 / 士兵）</summary>
        List<ObjectSortTitle> SortList;

        /// <summary>回写列表选中态时复用的索引缓存，避免每次点击都新建 List</summary>
        readonly List<int> listSelectIndexes = new List<int>();

        /// <summary>可选势力数量上限：优先按顶部已选势力名牌个数决定</summary>
        int MaxSelectCount =>
            selectedForceNameLabel != null && selectedForceNameLabel.Length > 0
                ? selectedForceNameLabel.Length
                : MaxSelect;

        protected override void Awake()
        {
            base.Awake();
            GameEvent.OnScenarioInit += OnScenarioInit;
        }

        /// <summary>
        /// 【泄漏修复】本窗口在 Awake 里订阅 OnScenarioInit，之前**没有**任何退订路径：
        /// 窗口按名字缓存、回主菜单时销毁重建，于是每重建一次就多留一份订阅
        /// （GameEventDiagnostics 的 shutdown-begin 跨次对比里 OnScenarioInit 逐轮 +1）。
        /// </summary>
        protected override void OnDestroy()
        {
            GameEvent.OnScenarioInit -= OnScenarioInit;
            base.OnDestroy();
        }

        void OnScenarioInit(Scenario scenario)
        {
            Clear();
        }

        public void Clear()
        {
            playerList.Clear();
            forceObjects.Clear();
            listInited = false;
        }

        /// <summary>
        /// 安全取剧本对象：集合为 null / 内部数组为 null / Id 越界 / 对象缺失，一律返回 null。
        ///
        /// 【为什么必须这样取】剧本三家集合（forceSet / personSet / citySet）在数据不完整时
        /// 会缺项 —— 原版剧本摘要只登记君主与军师（见 ShortScenario.AddSummaryPerson），
        /// 势力若没有君主就查不到人；普通剧本也可能缺项。直接写 <c>personSet[force.Governor]</c>
        /// 会拿到 null（或抛越界），紧接着 <c>governor.Name</c> 就是 NullReferenceException
        /// （实测栈：UIScenarioForceSelect.SetSelectedForceName 第 91 行）。
        /// </summary>
        /// <typeparam name="T">对象类型</typeparam>
        /// <param name="set">对象集合（可为 null）</param>
        /// <param name="id">对象 Id（0 表示无效值）</param>
        /// <returns>找到的对象；找不到返回 null</returns>
        static T GetSafe<T>(SangoObjectSet<T> set, int id) where T : SangoObject, new()
        {
            if (set == null || set.objects == null || id <= 0)
                return null;
            return set.Get(id);
        }

        void SetSelectedForceName()
        {
            ShortScenario scenario = targetScenario;
            for (int i = 0; i < selectedForceNameLabel.Length; i++)
            {
                if (scenario != null && i < playerList.Count)
                {
                    ShortForce force_sel = playerList[i];
                    // 君主 / 旗帜数据缺失时退化为占位文本与隐藏色块，选势力界面不能因此崩掉
                    ShortPerson governor = GetSafe(scenario.personSet, force_sel.Governor);
                    Flag flag = scenario.CommonData != null ? GetSafe(scenario.CommonData.Flags, force_sel.Flag) : null;
                    if (selectedForceNameLabel[i] != null)
                        selectedForceNameLabel[i].text = governor != null ? governor.Name : $"势力{force_sel.Id}";
                    if (selectedForceColorImg[i] != null)
                    {
                        selectedForceColorImg[i].enabled = flag != null;
                        if (flag != null)
                            selectedForceColorImg[i].color = flag.color;
                    }
                }
                else
                {
                    if (selectedForceNameLabel[i] != null)
                        selectedForceNameLabel[i].text = "";
                    if (selectedForceColorImg[i] != null)
                        selectedForceColorImg[i].enabled = false;
                }
            }
        }

        public override void OnOpen(params object[] objects)
        {
            targetScenario = (ShortScenario)objects[0];
            cityToggleList.Clear();
            ShortScenario scenario = targetScenario;
            // 地图数据缺失时直接退出：Map 为 null 时下面每一行都会空引用
            if (scenario == null || scenario.Map == null)
            {
                Sango.Log.Error("剧本数据缺失(地图 Map 为空)，势力选择界面无法初始化");
                return;
            }
            mapBounds_img.texture = MapRender.LoadBoundTex(scenario.Map.WorkContent);
            selectedForceCountLabel.text = $"{playerList.Count}/{MaxSelectCount}";
            scenarioNameLabel.text = scenario.GetDateName();
            if (playerList.Count > 0)
                ShowForce(playerList[playerList.Count - 1]);
            else
                ShowForce((ShortForce)null);
            SetSelectedForceName();
            //nextBtn.interactable = false;
            mapScaleSlider.SetValueWithoutNotify(0);
            UpdateMap(scenario, 0);

            // 列表展示：只列出至少拥有一座都市的势力（与 UpdateMap 只显示都市点位的口径一致）
            BuildForceObjects();
            BuildSortList();
            // 列表默认隐藏时 rect 尺寸不可靠，延迟到真正显示时再初始化；可见时立即初始化
            if (uIObjectDisplay != null && uIObjectDisplay.gameObject.activeInHierarchy)
                EnsureListInited();
        }

        /// <summary>
        /// 构建可选势力列表：至少拥有一座都市的势力才可在地图/列表中选中。
        /// 顺序沿用剧本 forceSet（Id 升序），保证列表初始顺序稳定。
        /// </summary>
        void BuildForceObjects()
        {
            forceObjects.Clear();
            if (targetScenario == null || targetScenario.forceSet == null)
                return;

            HashSet<int> ownedForceIds = new HashSet<int>();
            if (targetScenario.citySet != null)
            {
                targetScenario.citySet.ForEach(c =>
                {
                    if (c != null && c.IsCity() && c.BelongForceId > 0)
                        ownedForceIds.Add(c.BelongForceId);
                });
            }

            foreach (ShortForce force in targetScenario.forceSet)
            {
                if (force != null && ownedForceIds.Contains(force.Id))
                    forceObjects.Add(force);
            }
        }

        /// <summary>构建列表列定义（势力名 / 武将 / 都市 / 资金 / 粮食 / 士兵）</summary>
        void BuildSortList()
        {
            if (targetScenario == null)
            {
                SortList = null;
                return;
            }

            SortList = new List<ObjectSortTitle>
            {
                ShortForceSortFunction.SortByName(targetScenario),
                ShortForceSortFunction.SortByPersonCount(targetScenario),
                ShortForceSortFunction.SortByCityCount(targetScenario),
                ShortForceSortFunction.SortByTotalGold(targetScenario),
                ShortForceSortFunction.SortByTotalFood(targetScenario),
                ShortForceSortFunction.SortByTotalTroops(targetScenario),
            };
        }

        /// <summary>
        /// 首次显示列表时初始化 <see cref="UIObjectDisplayPlane"/>。
        /// 多选模式下点击行 = 选中/取消该势力，因此只挂 <see cref="UIObjectDisplayPlane.OnMultiSelectCall"/>。
        /// </summary>
        void EnsureListInited()
        {
            if (uIObjectDisplay == null || listInited)
                return;

            if (SortList == null)
                BuildSortList();
            if (forceObjects.Count == 0)
                BuildForceObjects();
            if (SortList == null)
                return;

            uIObjectDisplay.OnSelectCall = null;
            uIObjectDisplay.OnMultiSelectCall = OnForceMultiSelectCall;
            uIObjectDisplay.Init(forceObjects, SortList);
            listInited = true;
            // Init 会清空列表内部的多选状态，按当前已选势力恢复高亮
            SyncListSelection();
        }

        /// <summary>
        /// 列表多选回调：列表给的是"全量选中结果"（含取消），据此重建 playerList。
        /// 超出可选上限时截断，并由 <see cref="SyncListSelection"/> 回写高亮。
        /// </summary>
        void OnForceMultiSelectCall(List<int> indexes)
        {
            if (syncingList)
                return;

            playerList.Clear();
            int max = MaxSelectCount;
            if (indexes != null)
            {
                for (int i = 0; i < indexes.Count; i++)
                {
                    int index = indexes[i];
                    if (index < 0 || index >= forceObjects.Count)
                        continue;
                    ShortForce force = forceObjects[index] as ShortForce;
                    if (force == null || playerList.Contains(force))
                        continue;
                    if (playerList.Count >= max)
                        break;
                    playerList.Add(force);
                }
            }

            RefreshAllSelectionViews();
        }

        /// <summary>
        /// 统一刷新"已选势力"相关显示：计数、顶部名牌、地图点位高亮、列表选中态、详情面板。
        /// 地图点击与列表点击都走这里，保证两边状态一致。
        /// </summary>
        void RefreshAllSelectionViews()
        {
            if (selectedForceCountLabel != null)
                selectedForceCountLabel.text = $"{playerList.Count}/{MaxSelectCount}";

            if (unSelectBtn != null)
                unSelectBtn.interactable = playerList.Count > 0;

            SetSelectedForceName();
            SyncMapSelection();
            SyncListSelection();

            if (playerList.Count > 0)
                ShowForce(playerList[playerList.Count - 1]);
            else
                ShowForce((ShortForce)null);
        }

        /// <summary>把已选势力同步到地图点位的高亮状态</summary>
        void SyncMapSelection()
        {
            if (targetScenario == null || targetScenario.forceSet == null)
                return;

            for (int i = 0; i < cityToggleList.Count; i++)
            {
                UIMapCitySelectItem toggle = cityToggleList[i];
                if (toggle == null || toggle.shortCity == null)
                    continue;

                ShortForce force = GetSafe(targetScenario.forceSet, toggle.shortCity.BelongForceId);
                if (force == null)
                    continue;

                toggle.SetSelected(playerList.Contains(force));
            }
        }

        /// <summary>把已选势力同步到列表的选中高亮（SetMultiSelect 会回调，用 syncingList 防重入）</summary>
        void SyncListSelection()
        {
            if (uIObjectDisplay == null || !listInited)
                return;

            listSelectIndexes.Clear();
            for (int i = 0; i < forceObjects.Count; i++)
            {
                ShortForce force = forceObjects[i] as ShortForce;
                if (force != null && playerList.Contains(force))
                    listSelectIndexes.Add(i);
            }

            syncingList = true;
            uIObjectDisplay.SetMultiSelect(listSelectIndexes);
            syncingList = false;
        }

        public void OnMapScale(float scale)
        {
            UpdateMap(targetScenario, scale);
        }

        public void UpdateMap(ShortScenario scenario, float scale)
        {
            if (scenario == null || scenario.Map == null)
            {
                Sango.Log.Error("剧本数据缺失(地图 Map 为空)，跳过城池点位刷新");
                return;
            }
            // 点位对象按索引复用，toggle 列表每次重建：否则拖拽缩放（每帧调用）会让同一 toggle 被重复登记
            cityToggleList.Clear();
            int mapW = scenario.Map.Width;
            int mapH = scenario.Map.Height;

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
                    // 用 GetSafe：无主城池（BelongForceId <= 0）与"势力数据缺失"统一按不可选处理，
                    // 避免 forceSet[Id] 越界或拿到 null 后再解引用
                    ShortForce shortForce = GetSafe(scenario.forceSet, city.BelongForceId);
                    if (shortForce == null)
                    {
                        toggle.SetSelected(false).SetInavtive(true);
                    }
                    else
                    {
                        Flag flag = scenario.CommonData != null ? GetSafe(scenario.CommonData.Flags, shortForce.Flag) : null;
                        toggle.SetSelected(playerList.Contains(shortForce)).SetInavtive(false);
                        if (flag != null)
                            toggle.SetColor(flag.color);
                        toggle.onSelectShortAction = SetPlayer;
                    }
                    toggle.ShowName(city.Name);
                    cityToggleList.Add(toggle);
                }

                RectTransform rectTransform = cityObj.GetComponent<RectTransform>();
                float x = city.x * mapBounds.sizeDelta.x / scenario.Map.Width - mapBounds.sizeDelta.x / 2;
                float y = mapBounds.sizeDelta.y / 2 - city.y * mapBounds.sizeDelta.y / scenario.Map.Height;
                rectTransform.anchoredPosition = new Vector2(x, y);

                cityObj.SetActive(true);
            }
        }

        void ShowForce(ShortCity city)
        {
            if (city == null)
            {
                ShowForce((ShortForce)null);
                return;
            }

            ShortScenario scenario = targetScenario;
            ShortForce force = GetSafe(scenario.forceSet, city.BelongForceId);
            ShowForce(force);
        }

        void ShowForce(ShortForce force)
        {
            if (force == null)
            {
                forceNameLabel.text = "";
                forceHead.enabled = false;
                forceCityLabel.text = "";
                forceCityCountLabel.text = "";
                forcePersonCountLabel.text = "";
                forceDifficultyLabel.text = "";
                forceGoldLabel.text = "";
                forceFoodLabel.text = "";
                forceTroopsLabel.text = "";
                forceCounsellorLabel.text = "";
                forceOfficialLabel.text = "";
                forceFriendLabel.text = "";
                forceEnemyLabel.text = "";
                forceInfoLabel.text = "";


            }
            else
            {
                ShortScenario scenario = targetScenario;
                if (scenario == null) return;
                int personCount = 0;
                if (scenario.personSet != null)
                {
                    foreach (ShortPerson x in scenario.personSet)
                    {
                        if (x != null && x.BelongForceId == force.Id)
                            personCount++;
                    }
                }

                int cityCount = 0;
                int foodCount = 0;
                int troopsCount = 0;
                int goldCount = 0;

                // 君主 / 军师 / 都城一律安全取值：数据缺失时显示占位，不让详情面板崩掉
                ShortPerson governor = GetSafe(scenario.personSet, force.Governor);
                ShortPerson counsellor = null;
                if (force.Counsellor > 0)
                    counsellor = GetSafe(scenario.personSet, force.Counsellor);
                ShortCity centerCity = governor != null ? GetSafe(scenario.citySet, governor.BelongCityId) : null;
                if (scenario.citySet != null)
                {
                    foreach (ShortCity x in scenario.citySet)
                    {
                        if (x == null) continue;
                        if (x.BelongForceId == force.Id && x.BuildingType == 1)
                        {
                            cityCount++;
                            foodCount += x.food;
                            troopsCount += x.troops;
                            goldCount += x.gold;
                        }
                    }
                }
                forceNameLabel.text = governor != null ? governor.Name : $"势力{force.Id}";
                if (governor != null)
                {
                    forceHead.enabled = true;
                    forceHead.texture = GameRenderHelper.LoadHeadIcon(governor.headIconID, 2);
                }
                else
                {
                    forceHead.enabled = false;
                }
                forceCityLabel.text = centerCity != null ? centerCity.Name : "";
                forceCityCountLabel.text = cityCount.ToString();
                forcePersonCountLabel.text = personCount.ToString();
                forceDifficultyLabel.text = "";
                forceGoldLabel.text = goldCount.ToString();
                forceFoodLabel.text = foodCount.ToString();
                forceTroopsLabel.text = troopsCount.ToString();
                forceCounsellorLabel.text = counsellor?.Name ?? "";
                forceOfficialLabel.text = "";
                forceFriendLabel.text = "";
                forceEnemyLabel.text = "";
                forceInfoLabel.text = force.desc;
            }
        }

        public void SetPlayer(UIMapCitySelectItem item, ShortCity city, bool b)
        {
            if (city == null || city.BelongForceId <= 0)
                return;

            ShortForce force = GetSafe(targetScenario.forceSet, city.BelongForceId);
            if (force == null)
                return;

            if (b)
            {
                // 重复点击同一势力（同势力多城）只算一次
                if (playerList.Contains(force))
                    return;

                if (playerList.Count >= MaxSelectCount)
                {
                    // 已选满：撤销本次点击在地图上点亮的高亮
                    item?.SetSelected(false);
                    return;
                }
                playerList.Add(force);
            }
            else
            {
                if (!playerList.Remove(force))
                    return;
            }

            // 计数 / 名牌 / 地图高亮 / 列表高亮 / 详情统一刷新
            RefreshAllSelectionViews();
        }


        public void PointEnterItem(UIMapCitySelectItem item)
        {
            if (item.shortCity.BelongForceId <= 0)
                return;

            for (int i = 0; i < cityToggleList.Count; i++)
            {
                UIMapCitySelectItem toggle = cityToggleList[i];
                if (toggle.shortCity.BelongForceId == item.shortCity.BelongForceId)
                {
                    toggle.SetOver(true);
                }
            }

            ShowForce(item.shortCity);
        }

        public void PointExitItem(UIMapCitySelectItem item)
        {
            if (item.shortCity.BelongForceId <= 0)
                return;

            for (int i = 0; i < cityToggleList.Count; i++)
            {
                UIMapCitySelectItem toggle = cityToggleList[i];
                if (toggle.shortCity.BelongForceId == item.shortCity.BelongForceId)
                {
                    toggle.SetOver(false);
                }
            }

            // 移出后回到"最后选中的势力"，没有选中则清空详情
            if (playerList.Count > 0)
                ShowForce(playerList[playerList.Count - 1]);
            else
                ShowForce((ShortForce)null);
        }

        public override void OnClose()
        {
            for (int i = 0; i < cityList.Count; i++)
            {
                cityList[i].SetActive(false);
            }
        }

        public void OnReturn()
        {
            playerList.Clear();
            Scenario.CurSelected.Clear();
            Window.Instance.Open("window_scenario_select");
            Window.Instance.Close("window_scenario_force_select");
        }

        /// <summary>
        /// 取势力的"君主所在城池"世界坐标，作为进入游戏时的初始镜头。
        ///
        /// 任何一环数据缺失都返回 false 并记录日志，调用方跳过即可 —— 不再抛
        /// <see cref="System.NullReferenceException"/> 打断"开始游戏"。
        ///
        /// 【为什么需要】<see cref="ShortScenario.personSet"/> / <see cref="ShortScenario.citySet"/>
        /// 字段没有挂 [JsonConverter]，走的是 Newtonsoft 默认反序列化；剧本文件里一旦缺少
        /// objects 数组（写成 null 或整个字段缺失），索引器 <c>personSet[id]</c> 会直接取
        /// <c>objects[id]</c> 而抛 NullReferenceException（实测栈：
        /// UIScenarioForceSelect.StartGame → 第 421 行）。改用 <see cref="SangoObjectSet{T}.Get"/>，
        /// 它在 <c>Check()</c> 里先判越界，越界/缺失统一返回 null。
        /// </summary>
        /// <param name="force">要定位的势力</param>
        /// <param name="position">输出：君主所在城池的世界坐标</param>
        /// <returns>true = 定位成功</returns>
        bool TryGetForceViewPosition(ShortForce force, out Vector3 position)
        {
            position = Vector3.zero;
            if (force == null || targetScenario == null)
                return false;

            if (targetScenario.personSet == null || targetScenario.personSet.objects == null)
            {
                Sango.Log.Error($"剧本[{targetScenario.Name}] 缺少武将数据(personSet)，无法定位势力[{force.Id}]的君主");
                return false;
            }

            ShortPerson person = targetScenario.personSet.Get(force.Governor);
            if (person == null)
            {
                Sango.Log.Error($"剧本[{targetScenario.Name}] 势力[{force.Id}] 的君主 Id={force.Governor} 在武将表中不存在");
                return false;
            }

            if (targetScenario.citySet == null || targetScenario.citySet.objects == null)
            {
                Sango.Log.Error($"剧本[{targetScenario.Name}] 缺少城池数据(citySet)，无法定位君主[{person.Id}]所在城池");
                return false;
            }

            ShortCity city = targetScenario.citySet.Get(person.BelongCityId);
            if (city == null)
            {
                Sango.Log.Error($"剧本[{targetScenario.Name}] 君主[{person.Id}] 的所属城池 Id={person.BelongCityId} 在城池表中不存在");
                return false;
            }

            if (targetScenario.Map == null)
            {
                Sango.Log.Error($"剧本[{targetScenario.Name}] 缺少地图数据(Map)，无法换算镜头坐标");
                return false;
            }

            position = targetScenario.Map.Coords2Position(city.x, city.y);
            return true;
        }

        public void StartGame()
        {
            List<int> forceIds = new List<int>();
            for (int i = 0; i < playerList.Count; i++)
                forceIds.Add(playerList[i].Id);
            bool isFind = false;
            for (int j = 0; j < playerList.Count; j++)
            {
                // 确定第一个视角
                if (targetScenario == null || targetScenario.forceSet == null)
                {
                    Sango.Log.Error("剧本数据缺失(forceSet)，跳过初始镜头定位");
                    break;
                }
                foreach (ShortForce x in targetScenario.forceSet)
                {
                    if (x == null) continue;
                    if (playerList[j].Id == x.Id)
                    {
                        // 用安全取值：剧本数据缺失时只丢镜头，不再抛异常打断开始游戏
                        if (TryGetForceViewPosition(x, out Vector3 position))
                        {
                            Scenario.CurSelected.View = new ScenarioView()
                            {
                                cameraPosition = position,
                                cameraRotation = new Vector3(40f, -50f, 0f),
                                cameraDistance = 400f
                            };
                            isFind = true;
                        }
                        break;
                    }
                }
                if (isFind) break;
            }

            //if(Scenario.CurSelected.View == null)
            //{
            //    for (int j = 0; j < playerList.Count; j++)
            //    {
            //        ScenarioPersonAddData scenarioAddon = UIScenarioAddonMenu.AddData;
            //        foreach (var item in scenarioAddon.NewForces)
            //        {
            //            if (playerList[j].Id == item.ForceId)
            //            {
            //                ShortCity city = item.CapitalCity;
            //                Vector3 position = targetScenario.Map.Coords2Position(city.x, city.y);
            //                Scenario.CurSelected.View = new ScenarioView()
            //                {
            //                    cameraPosition = position,
            //                    cameraRotation = new Vector3(40f, -50f, 0f),
            //                    cameraDistance = 400f
            //                };
            //                isFind = true;
            //                break;
            //            }
            //            if (isFind) break;
            //        }
            //    }
            //}


            if (playerList.Count == 0)
            {
                // 一个势力都没选（上帝模式）：随便挑第一个能定位的势力当镜头，
                // 同样走安全取值，数据缺失时只是没有初始镜头，不影响进入游戏。
                if (targetScenario != null && targetScenario.forceSet != null)
                {
                    foreach (ShortForce x in targetScenario.forceSet)
                    {
                        ShortForce force = x;
                        if (force == null) continue;
                        if (!TryGetForceViewPosition(force, out Vector3 position)) continue;
                        Scenario.CurSelected.View = new ScenarioView()
                        {
                            cameraPosition = position,
                            cameraRotation = new Vector3(40f, -50f, 0f),
                            cameraDistance = 400f
                        };
                        break;
                    }
                }
            }
            Scenario.CurSelected.Info.playerForceList = forceIds.ToArray();
            Window.Instance.Open("window_scenario_variables", targetScenario);
            Window.Instance.Close("window_scenario_force_select");
            //
            //Window.Instance.Open("window_loading");
            //Window.Instance.Close("window_scenario_force_select");
            //Scenario.StartScenario(Scenario.CurSelected, forceIds);
        }

        public void OnNext()
        {
            if (playerList.Count == 0)
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.Normal, "未选择任何势力,将进入上帝放置模式,确定进入游戏吗??", () =>
                {
                    StartGame();
                });
                return;
            }

            StartGame();
        }

        public void Update()
        {
            //GameObject gameObject = EventSystem.current.currentSelectedGameObject;
            //if (gameObject != null)
            //{
            //    Debug.LogError(gameObject.name);
            //}
        }

        public void UnSelectAllPlayer()
        {
            playerList.Clear();
            if (uIObjectDisplay != null && uIObjectDisplay.OnMultiSelectCall != null)
                uIObjectDisplay.UnSelectAll();      // 内部会回调 OnForceMultiSelectCall 统一刷新
            else
                RefreshAllSelectionViews();
        }

        /// <summary>
        /// 切换"地图选择 / 列表选择"两种展示形式。
        /// 列表初次显示时才初始化（隐藏状态下 RectTransform 尺寸不可靠）。
        /// </summary>
        public void SwitchSelectShow()
        {
            showList = !showList;

            if (mapObject != null)
                mapObject.SetActive(!showList);

            if (uIObjectDisplay != null)
            {
                // 先激活再初始化，保证 Init 里读到的 mask 尺寸是有效值
                uIObjectDisplay.gameObject.SetActive(showList);
                if (showList)
                    EnsureListInited();
            }
        }
    }
}
