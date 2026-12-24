using Sango.Core;
using Sango.Tools.UndoRedo;
using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json;
using UnityEngine;

namespace Sango.Tools
{
    /// <summary>
    /// 城池属性编辑窗口
    /// 功能说明:
    /// 1. 窗口左侧提供城池列表,支持点击切换编辑目标;
    /// 2. 支持从地图笔刷打开窗口,左侧列表默认选中当前城池;
    /// 3. 只暴露带[JsonProperty]标记的字段,字段名使用翻译后的中文显示;
    /// 4. 带明显数据ID的字段(所属势力/军团/城池/建筑类型/所属州/城市等级等)提供下拉菜单做映射选取。
    /// </summary>
    public class CityPropertyEditorWindow : EditorWindow
    {
        // ==================== 布局常量 ====================

        /// <summary>
        /// 左侧城池列表宽度
        /// </summary>
        private const float CITY_LIST_WIDTH = 200f;

        /// <summary>
        /// 属性名标签宽度
        /// </summary>
        private const float LABEL_WIDTH = 110f;

        /// <summary>
        /// 属性值控件宽度
        /// </summary>
        private const float VALUE_WIDTH = 170f;

        // ==================== 窗口状态 ====================

        /// <summary>
        /// 当前剧本引用
        /// </summary>
        private Scenario scenario;

        /// <summary>
        /// 撤销重做管理器引用
        /// </summary>
        private UndoRedoManager undoRedoManager;

        /// <summary>
        /// 当前选中的城池
        /// </summary>
        private City selectedCity;
        internal Action<City> SelectionChanged;

        /// <summary>
        /// 左侧城池列表滚动位置
        /// </summary>
        private Vector2 cityListScroll = Vector2.zero;

        /// <summary>
        /// 右侧属性面板滚动位置
        /// </summary>
        private Vector2 propertyScroll = Vector2.zero;

        /// <summary>
        /// 添加库存时选择的道具下拉索引
        /// </summary>
        private ItemType selectedItem;
        readonly List<SangoObject> choices = new List<SangoObject>();
        string choiceField;
        Vector2 choiceScroll;

        /// <summary>
        /// 添加库存时输入的数量文本
        /// </summary>
        private string addItemCountText = "1";

        // ==================== 字段中文名翻译表 ====================

        /// <summary>
        /// 字段名到中文显示名的翻译表
        /// </summary>
        private static readonly Dictionary<string, string> FieldDisplayNames = new Dictionary<string, string>
        {
            // 基础信息(SangoObject)
            { "Id", "ID" },
            { "Name", "名称" },
            { "IsAlive", "是否存活" },
            { "ActionOver", "是否行动完毕" },

            // 建筑属性(BuildingBase)
            { "BelongForceId", "所属势力" },
            { "BelongCorpsId", "所属军团" },
            { "BelongCityId", "所属城池" },
            { "BuildingTypeId", "建筑类型" },
            { "durability", "当前耐久" },
            { "x", "X坐标" },
            { "y", "Y坐标" },
            { "rot", "旋转值" },
            { "heightOffset", "高度偏移" },
            { "model", "模型" },
            { "isComplate", "是否建造完成" },
            { "isUpgrading", "是否升级中" },
            { "isWorking", "是否工作中" },

            // 城市属性(City)
            { "food", "粮食" },
            { "gold", "金钱" },
            { "population", "城市人口" },
            { nameof(City.ruralPopulation), "农村人口" },
            { "workingAppointType", "工作委任类型" },
            { "itemStore", "库存" },
            { "commerce", "商业值" },
            { "agriculture", "农业值" },
            { "popularSupport", "民心" },
            { "security", "治安" },
            { "energy", "战意" },
            { "morale", "士气" },
            { "hasBusiness", "商人比例" },
            { "troops", "兵力" },
            { "woundedTroops", "伤兵" },
            { "troopsLimit", "可容纳兵力" },
            { "storeLimit", "仓库大小" },
            { "goldLimit", "金库大小" },
            { "foodLimit", "粮仓大小" },
            { "baseGainGold", "基础金钱收入" },
            { "baseGainFood", "基础粮食收入" },
            { "commerceLimit", "最大商业值" },
            { "agricultureLimit", "最大农业值" },
            { "durabilityLimit", "最大耐久" },
            { "ProvinceId", "所属州" },
            { "NeighborList", "相邻城市" },
            { "CityLevelTypeId", "城市等级" },
            { "jobCounter", "工作计数" },
            { "bumperHarvestRemainingMonths", "丰收剩余月数" },
            { "lastItemDiscoverTurn", "上次发现道具" },
            { "lastRumorTurn", "上次流言回合" },
            { "specialty", "特产编号" },
            { "disasterBits", "灾害标记" },
            { "nextDisasterBits", "下月灾害" },
            { "rate", "粮价指数" },
            { "featureIds", "建筑特色" },
            { "barbarianTribe", "部族编号" },
        };

        // ==================== 字段显示顺序 ====================

        /// <summary>
        /// 字段显示顺序(未在此列表中的字段排在最后)
        /// </summary>
        private static readonly string[] FieldOrder =
        {
            "Id", "Name",
            "BelongForceId", "BelongCorpsId", "BelongCityId", "BuildingTypeId",
            // 耐久与最大耐久紧邻显示
            "durability", "durabilityLimit", "model",
            "food", "gold", "population", nameof(City.ruralPopulation),
            "itemStore",
            "security", "morale", "troops",
            "troopsLimit", "storeLimit", "goldLimit", "foodLimit",
            "baseGainGold", "baseGainFood",
            "ProvinceId", "CityLevelTypeId",
        };

        // ==================== 数值范围表 ====================

        /// <summary>
        /// 整型字段的取值范围(未配置的字段使用默认大范围)
        /// </summary>
        private static readonly Dictionary<string, Vector2Int> FieldIntRanges = new Dictionary<string, Vector2Int>
        {
            { "popularSupport", new Vector2Int(0, 100) },
            { "hasBusiness", new Vector2Int(0, 100) },
            { "energy", new Vector2Int(0, 100) },
            { "morale", new Vector2Int(0, 100) },
            { "security", new Vector2Int(0, 100) },
        };

        /// <summary>
        /// 浮点字段的取值范围(未配置的字段使用默认大范围)
        /// </summary>
        private static readonly Dictionary<string, Vector2> FieldFloatRanges = new Dictionary<string, Vector2>
        {
            { "rot", new Vector2(0f, 360f) },
            { "heightOffset", new Vector2(-100f, 100f) },
        };

        // ==================== ID 映射字段配置 ====================

        /// <summary>
        /// 存储为int但对应场景对象ID的字段名集合,编辑时提供下拉映射
        /// </summary>
        private static readonly HashSet<string> IntIdFieldNames = new HashSet<string>
        {
            "BelongForceId", "BelongCorpsId", "BelongCityId", "BuildingTypeId", "ProvinceId", "CityLevelTypeId",
        };

        /// <summary>
        /// 不需要在窗口中编辑的字段名集合(如位置坐标、相邻城市、运行时状态等)
        /// </summary>
        private static readonly HashSet<string> HiddenFieldNames = new HashSet<string>
        {
            // 基础信息(SangoObject)
            "IsAlive", "ActionOver",
            // 建筑属性(BuildingBase)
            "x", "y", "rot", "heightOffset", "isComplate", "isUpgrading", "isWorking",
            // 城市属性(City)
            "workingAppointType", "commerce", "agriculture", "commerceLimit", "agricultureLimit",
            "woundedTroops", "hasBusiness", "popularSupport", "energy", "jobCounter",
            // 相邻城市列表
            "NeighborList", "NeighborList_list",
        };

        /// <summary>
        /// 需要紧跟上一个字段显示、不插入分组标题的字段名集合(如最大耐久紧跟当前耐久)
        /// </summary>
        private static readonly HashSet<string> FollowFieldNames = new HashSet<string>
        {
            "durabilityLimit",
        };

        // ==================== JsonProperty 成员缓存 ====================

        /// <summary>
        /// 城市类所有带[JsonProperty]标记的字段和属性缓存
        /// </summary>
        private static MemberInfo[] cachedJsonMembers;

        /// <summary>
        /// 获取城市类所有带[JsonProperty]标记的成员
        /// </summary>
        private static MemberInfo[] JsonMembers
        {
            get
            {
                if (cachedJsonMembers == null)
                {
                    cachedJsonMembers = CollectJsonMembers();
                }
                return cachedJsonMembers;
            }
        }

        // ==================== 公共接口 ====================

        /// <summary>
        /// 初始化窗口(从地图笔刷打开时调用)
        /// </summary>
        /// <param name="scenario">当前剧本</param>
        /// <param name="undoRedoManager">撤销重做管理器</param>
        /// <param name="city">默认选中的城池</param>
        public void Initialize(Scenario scenario, UndoRedoManager undoRedoManager, City city)
        {
            this.scenario = scenario;
            this.undoRedoManager = undoRedoManager;

            // 先设置窗口矩形,保证左侧列表滚动计算使用正确的可视区域高度
            float windowWidth = 840f;
            float windowHeight = 640f;
            windowRect = new UnityEngine.Rect(
                Screen.width / 2 - windowWidth / 2,
                Mathf.Max(MENU_BAR_HEIGHT, Screen.height / 2 - windowHeight / 2),
                windowWidth,
                windowHeight
            );

            SetCity(city);
            this.visible = true;
        }

        /// <summary>
        /// 切换当前编辑的城池
        /// </summary>
        /// <param name="city">新的城池</param>
        public void SetCity(City city)
        {
            if (selectedCity != null && selectedCity.Render != null)
            {
                selectedCity.Render.SetFlash(false);
            }
            selectedCity = city;
            choices.Clear();
            choiceField = null;
            SelectionChanged?.Invoke(city);
            showList = false;
            if (selectedCity != null && selectedCity.Render != null)
            {
                selectedCity.Render.SetFlash(true);
            }
            // 滚动左侧列表,确保选中的城池显示在可视区域内
            cityListScroll = ComputeCityListScroll();
            propertyScroll = Vector2.zero;
        }

        // ==================== 窗口绘制 ====================

        /// <summary>
        /// 绘制窗口主循环
        /// </summary>
        private new void OnGUI()
        {
            if (visible)
            {
                if (MapEditor.TouchMode)
                {
                    var bounds = MapEditor.GuiBounds;
                    windowRect.size = new Vector2(Mathf.Min(540, bounds.width - 12), bounds.height - 12);
                }
                DrawAuxiliary(OnDrawWindow);
            }
        }

        /// <summary>
        /// 绘制窗口主体内容
        /// </summary>
        private void OnDrawWindow(int winId)
        {
            DrawTitleBar();

            if (scenario == null || scenario.citySet == null)
            {
                GUILayout.Label("未加载剧本,无法编辑城池属性");
                return;
            }
            if (choiceField != null)
            {
                DrawChoices();
                return;
            }
            if (MapEditor.TouchMode)
            {
                if (!showList && selectedCity != null)
                {
                    if (GUILayout.Button("切换城池")) showList = true;
                    MapEditor.DrawScrollButtons(ref propertyScroll);
                    DrawPropertyPanel();
                }
                else
                {
                    MapEditor.DrawScrollButtons(ref cityListScroll);
                    DrawCityListPanel();
                }
                return;
            }

            GUILayout.BeginHorizontal();
            DrawCityListPanel();
            if (selectedCity != null) DrawPropertyPanel();
            else GUILayout.Label("请选择城池");
            GUILayout.EndHorizontal();
        }

        bool showList;

        /// <summary>
        /// 绘制窗口标题栏
        /// </summary>
        private void DrawTitleBar()
        {
            GUILayout.BeginHorizontal();
            string title = selectedCity != null ? $"城市属性编辑: {selectedCity.Name}" : "城市属性编辑";
            GUIStyle titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontStyle = FontStyle.Bold,
                fontSize = 16,
                alignment = TextAnchor.MiddleCenter,
            };
            GUILayout.Label(title, titleStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("×", GUILayout.Width(MapEditor.TouchMode ? 44 : 30)))
            {
                CloseWindow();
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(5);
            GUILayout.Label("", GUI.skin.horizontalSlider);
            GUILayout.Space(5);
        }

        /// <summary>
        /// 绘制左侧城池列表
        /// </summary>
        private void DrawCityListPanel()
        {
            float listWidth = MapEditor.TouchMode ? windowRect.width - 28 : CITY_LIST_WIDTH;
            GUILayout.BeginVertical(GUILayout.Width(listWidth));
            GUILayout.Label("城池列表", new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 13 });

            cityListScroll = GUILayout.BeginScrollView(cityListScroll, GUILayout.Width(listWidth), GUILayout.ExpandHeight(true));

            List<City> cities = GetSortedCities();

            if (cities.Count == 0)
            {
                GUILayout.Label("暂无城池");
            }

            for (int row = 0; row < cities.Count; row++)
            {
                City city = cities[row];
                bool isSelected = city == selectedCity;
                if (isSelected)
                {
                    GUI.backgroundColor = new Color(0.4f, 0.75f, 1f);
                }
                if (GUILayout.Button($"{city.Id}.{city.Name}", GUILayout.Width(listWidth - 30)))
                {
                    SetCity(city);
                }
                GUI.backgroundColor = Color.white;
            }

            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        /// <summary>
        /// 获取按ID排序的城池列表
        /// </summary>
        private readonly List<City> cityRows = new List<City>();

        private List<City> GetSortedCities()
        {
            cityRows.Clear();
            // The data set is indexed by ID. Slot 0 is a placeholder, Count is capacity.
            var entries = scenario?.citySet?.objects;
            if (entries != null)
                for (int i = 1; i < entries.Length; i++)
                    if (entries[i] != null) cityRows.Add(entries[i]);
            return cityRows;
        }

        /// <summary>
        /// 计算左侧城池列表滚动位置,确保选中的城池显示在可视区域内
        /// </summary>
        private Vector2 ComputeCityListScroll()
        {
            if (selectedCity == null)
            {
                return cityListScroll;
            }
            List<City> cities = GetSortedCities();
            int index = cities.IndexOf(selectedCity);
            if (index < 0)
            {
                return cityListScroll;
            }
            // 列表项高度(按钮高度加间距),需与DrawCityListPanel保持一致
            const float itemHeight = 39f;
            float contentHeight = cities.Count * itemHeight;
            // 滚动区域可视高度估算(窗口高度减去标题栏和列表头部区域)
            float viewHeight = windowRect.height - MENU_BAR_HEIGHT - 60f;
            float targetY = index * itemHeight;
            float maxY = System.Math.Max(0f, contentHeight - viewHeight);
            return new Vector2(cityListScroll.x, Mathf.Clamp(targetY, 0f, maxY));
        }

        /// <summary>
        /// 绘制右侧属性面板
        /// </summary>
        private void DrawPropertyPanel()
        {
            propertyScroll = GUILayout.BeginScrollView(propertyScroll, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            string currentGroup = null;
            MemberInfo previousMember = null;
            foreach (MemberInfo member in JsonMembers)
            {
                string group = GetGroupTitle(member);
                // 跳过不需要在窗口中编辑的字段(位置坐标、相邻城市等)
                if (HiddenFieldNames.Contains(member.Name) || (member.Name == nameof(City.BelongCityId) && selectedCity.IsCity()))
                {
                    continue;
                }
                // 需要紧邻上一个字段显示的成员(如最大耐久)不再插入分组标题
                bool isFollow = previousMember != null && FollowFieldNames.Contains(member.Name);
                if (!isFollow && group != currentGroup)
                {
                    currentGroup = group;
                    DrawGroupTitle(group);
                }
                DrawMember(member);
                previousMember = member;
            }

            GUILayout.EndScrollView();
        }

        /// <summary>
        /// 绘制属性分组标题
        /// </summary>
        /// <param name="title">分组标题</param>
        private void DrawGroupTitle(string title)
        {
            MapEditor.DrawSection(title);
        }

        // ==================== 成员绘制 ====================

        /// <summary>
        /// 绘制单个JsonProperty成员
        /// </summary>
        /// <param name="member">成员信息</param>
        private void DrawMember(MemberInfo member)
        {
            // 跳过不需要在窗口中编辑的字段(位置坐标、相邻城市等)
            if (HiddenFieldNames.Contains(member.Name))
            {
                return;
            }

            Type type = GetMemberType(member);
            object value = GetValue(member, selectedCity);
            string displayName = GetDisplayName(member);

            GUILayout.BeginHorizontal();
            GUILayout.Label(displayName, GUILayout.Width(LABEL_WIDTH));

            if (member.Name == "Id")
            {
                // 对象ID为标识字段,只读显示
                GUILayout.Label(value != null ? value.ToString() : "0");
            }
            else if (type == typeof(int))
            {
                if (IntIdFieldNames.Contains(member.Name))
                {
                    DrawIntIdPopup(member, (int)value);
                }
                else
                {
                    DrawIntField(member, (int)value);
                }
            }
            else if (member.Name == nameof(City.ruralPopulation))
            {
                DrawRuralPopulation((int?)value);
            }
            else if (type == typeof(float))
            {
                DrawFloatField(member, (float)value);
            }
            else if (type == typeof(byte))
            {
                DrawByteField(member, (byte)value);
            }
            else if (type == typeof(bool))
            {
                DrawBoolField(member, (bool)value);
            }
            else if (type == typeof(string))
            {
                DrawStringField(member, value as string);
            }
            else if (type == typeof(ItemStore))
            {
                DrawItemStoreSummary(value as ItemStore);
            }
            else if (type == typeof(Dictionary<int, int>))
            {
                DrawDictionarySummary(value as Dictionary<int, int>);
            }
            else if (value is int[] ids)
            {
                GUILayout.Label(string.Join("、", ids), GUILayout.Width(VALUE_WIDTH));
            }
            else
            {
                // 其他复杂类型只读显示类型名
                GUILayout.Label($"[{type.Name}]");
            }

            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// 绘制整型字段输入框
        /// </summary>
        private void DrawIntField(MemberInfo member, int value)
        {
            // 值为0的治安/士气按默认值显示,避免新城市直接显示0
            int displayValue = GetDefaultDisplayValue(member.Name, value);
            string text = GUILayout.TextField(displayValue.ToString(), GUILayout.Width(VALUE_WIDTH));
            if (int.TryParse(text, out int newValue) && newValue != displayValue)
            {
                Vector2Int range = GetIntRange(member.Name);
                newValue = Mathf.Clamp(newValue, range.x, range.y);
                if (newValue != displayValue)
                {
                    CreateEditCommand(member.Name, value, newValue, $"修改城市{GetDisplayName(member)}: {displayValue} -> {newValue}");
                }
            }
        }

        private void DrawRuralPopulation(int? value)
        {
            string previous = value?.ToString() ?? "";
            string text = GUILayout.TextField(previous, GUILayout.Width(VALUE_WIDTH));
            GUILayout.Label("留空为未设置");
            if (text == previous) return;

            int? next = null;
            if (!string.IsNullOrWhiteSpace(text))
            {
                if (!int.TryParse(text, out int parsed)) return;
                next = Mathf.Clamp(parsed, 0, HantuPopulation.RuralCapacity(selectedCity));
            }
            if (next == value) return;

            if (undoRedoManager == null)
                selectedCity.ruralPopulation = next;
            else
                CreateEditCommand(nameof(City.ruralPopulation), value, next, "修改农村人口");
        }

        /// <summary>
        /// 获取字段的默认显示值(值为0时按字段默认值显示,不修改实际数据)
        /// </summary>
        private static int GetDefaultDisplayValue(string fieldName, int value)
        {
            if (value != 0)
            {
                return value;
            }
            switch (fieldName)
            {
                case "security":
                    // 治安默认90
                    return 90;
                case "morale":
                    // 士气默认80
                    return 80;
            }
            return value;
        }

        /// <summary>
        /// 绘制浮点字段输入框
        /// </summary>
        private void DrawFloatField(MemberInfo member, float value)
        {
            string original = value.ToString("G9");
            string text = GUILayout.TextField(original, GUILayout.Width(VALUE_WIDTH));
            if (text != original && float.TryParse(text, out float newValue)
                && !float.IsInfinity(newValue) && !float.IsNaN(newValue) && newValue != value)
            {
                Vector2 range = GetFloatRange(member.Name);
                newValue = Mathf.Clamp(newValue, range.x, range.y);
                if (newValue != value)
                {
                    CreateEditCommand(member.Name, value, newValue, $"修改城市{GetDisplayName(member)}: {value:F2} -> {newValue:F2}");
                }
            }
        }

        /// <summary>
        /// 绘制字节字段输入框
        /// </summary>
        private void DrawByteField(MemberInfo member, byte value)
        {
            string text = GUILayout.TextField(value.ToString(), GUILayout.Width(VALUE_WIDTH));
            if (int.TryParse(text, out int newValue) && newValue != value)
            {
                Vector2Int range = GetIntRange(member.Name);
                newValue = Mathf.Clamp(newValue, range.x, Mathf.Min(range.y, 255));
                byte newByteValue = (byte)newValue;
                if (newByteValue != value)
                {
                    CreateEditCommand(member.Name, value, newByteValue, $"修改城市{GetDisplayName(member)}: {value} -> {newByteValue}");
                }
            }
        }

        /// <summary>
        /// 绘制布尔字段开关
        /// </summary>
        private void DrawBoolField(MemberInfo member, bool value)
        {
            bool newValue = GUILayout.Toggle(value, "", GUILayout.Width(VALUE_WIDTH));
            if (newValue != value)
            {
                CreateEditCommand(member.Name, value, newValue, $"修改城市{GetDisplayName(member)}: {value} -> {newValue}");
            }
        }

        /// <summary>
        /// 绘制字符串字段输入框
        /// </summary>
        private void DrawStringField(MemberInfo member, string value)
        {
            string safeValue = value ?? "";
            string newValue = GUILayout.TextField(safeValue, GUILayout.Width(VALUE_WIDTH));
            if (newValue != safeValue)
            {
                CreateEditCommand(member.Name, value, newValue, $"修改城市{GetDisplayName(member)}: {safeValue} -> {newValue}");
            }
        }

        /// <summary>
        /// 绘制int型ID字段的下拉菜单映射
        /// </summary>
        private void DrawIntIdPopup(MemberInfo member, int value)
        {
            SangoObject current = null;
            if (value > 0)
            {
                switch (member.Name)
                {
                    case nameof(City.BelongForceId): current = scenario.forceSet?.Get(value); break;
                    case nameof(City.BelongCorpsId): current = scenario.corpsSet?.Get(value); break;
                    case nameof(City.BelongCityId): current = scenario.citySet?.Get(value); break;
                    case nameof(City.BuildingTypeId): current = scenario.CommonData?.BuildingTypes?.Get(value); break;
                    case nameof(City.CityLevelTypeId): current = scenario.CommonData?.CityLevelTypes?.Get(value); break;
                    case nameof(City.ProvinceId): current = scenario.CommonData?.Provinces?.Get(value); break;
                }
            }
            string label = current != null ? ChoiceName(current) : value > 0 ? $"缺失  {value}" : "无";
            if (GUILayout.Button(label, GUILayout.Width(VALUE_WIDTH))) OpenChoices(member.Name);
        }

        static string ChoiceName(SangoObject obj) => $"{obj.Id}. {obj.Name}";

        // 在属性窗内部切换选择页，使用同一安全区、缩放和滚动规则。仅打开时枚举候选。
        void OpenChoices(string field)
        {
            GUI.FocusControl(null);
            choiceScroll = Vector2.zero;
            choiceField = field;
            choices.Clear();
            var common = scenario.CommonData;
            switch (field)
            {
                case nameof(City.BelongForceId):
                    scenario.forceSet?.ForEach(obj => choices.Add(obj));
                    break;
                case nameof(City.BelongCorpsId):
                    scenario.corpsSet?.ForEach(obj => choices.Add(obj));
                    break;
                case nameof(City.BelongCityId):
                    scenario.citySet?.ForEach(obj => { if (obj != selectedCity && obj.IsCity()) choices.Add(obj); });
                    break;
                case nameof(City.BuildingTypeId):
                    common?.BuildingTypes?.ForEach(obj => { if (CompatibleType(selectedCity, obj)) choices.Add(obj); });
                    break;
                case nameof(City.CityLevelTypeId):
                    common?.CityLevelTypes?.ForEach(obj => choices.Add(obj));
                    break;
                case nameof(City.ProvinceId):
                    common?.Provinces?.ForEach(obj => choices.Add(obj));
                    break;
                case nameof(City.itemStore):
                    common?.ItemTypes?.ForEach(obj => choices.Add(obj));
                    break;
            }
        }

        // 剧本反序列化根据 2、3 两个建筑 ID 分别创建 Gate 和 Port，编辑时不可跨类型。
        internal static bool CompatibleType(City city, BuildingType type)
        {
            if (city == null || type == null) return false;
            if (city is Port) return type.Id == 3 && type.kind == (int)BuildingKindType.Port;
            if (city is Gate) return type.Id == 2 && type.kind == (int)BuildingKindType.Gate;
            return type.Id != 2 && type.Id != 3 &&
                (type.kind == (int)BuildingKindType.City || type.kind == (int)BuildingKindType.LittleCity);
        }

        void DrawChoices()
        {
            string field = choiceField;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("返回", GUILayout.Width(80))) choiceField = null;
            GUILayout.Label("选择" + FieldDisplayNames[field]);
            GUILayout.EndHorizontal();
            if (MapEditor.TouchMode) MapEditor.DrawScrollButtons(ref choiceScroll);
            choiceScroll = GUILayout.BeginScrollView(choiceScroll, GUILayout.ExpandHeight(true));
            if (field == nameof(City.BelongForceId) || field == nameof(City.BelongCorpsId) || field == nameof(City.ProvinceId))
                if (GUILayout.Button("无")) Choose(field, null);
            if (choices.Count == 0) GUILayout.Label("剧本中没有可用项目");
            for (int i = 0; i < choices.Count; i++)
            {
                var obj = choices[i];
                if (obj != null && GUILayout.Button(ChoiceName(obj))) Choose(field, obj);
            }
            GUILayout.EndScrollView();
        }

        void Choose(string field, SangoObject choice)
        {
            choiceField = null;
            if (field == nameof(City.itemStore))
            {
                selectedItem = choice as ItemType;
                return;
            }
            var command = ReferenceChange(scenario, selectedCity, field, choice, out string message);
            if (command != null) Apply(command);
            if (message != null) MapEditor.Active?.autoSave?.ShowSaveNotification(message);
        }

        /// <summary>
        /// 绘制库存编辑面板(道具列表展示与添加控件)
        /// </summary>
        private void DrawItemStoreSummary(ItemStore store)
        {
            if (store == null)
            {
                return;
            }

            GUILayout.BeginVertical();
            if (store.Items.Count == 0)
            {
                GUILayout.Label("空", GUILayout.Width(VALUE_WIDTH));
            }
            else
            {
                foreach (KeyValuePair<int, int> pair in store.Items)
                {
                    ItemType itemType = GetItemType(pair.Key);
                    string itemName = itemType != null ? itemType.Name : $"道具{pair.Key}";
                    GUILayout.Label($"{itemName} x{pair.Value}", GUILayout.Width(VALUE_WIDTH));
                }
            }

            if (GUILayout.Button(selectedItem != null ? ChoiceName(selectedItem) : "选择道具", GUILayout.Width(VALUE_WIDTH)))
                OpenChoices(nameof(City.itemStore));
            GUILayout.BeginHorizontal();
            addItemCountText = GUILayout.TextField(addItemCountText, GUILayout.Width(90));
            if (GUILayout.Button("添加", GUILayout.Width(70)) &&
                int.TryParse(addItemCountText, out int count) && count > 0)
                AddItemToStore(selectedItem, count);
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
        }

        private ItemType GetItemType(int storeKindId) => scenario?.CommonData?.ItemTypes?.Get(storeKindId);

        /// <summary>
        /// 向城池库存中添加道具并记录撤销命令
        /// </summary>
        private void AddItemToStore(ItemType itemType, int number)
        {
            if (selectedCity == null || itemType == null || number <= 0)
            {
                return;
            }
            ItemStore store = selectedCity.itemStore;
            if (store == null)
            {
                return;
            }
            if (store.TotalNumber > int.MaxValue - number) return;
            ItemStore newStore = store.Copy();
            newStore.Add(itemType, number);
            CreateEditCommand("itemStore", store, newStore, $"为城市{selectedCity.Name}添加道具 {itemType.Name} x{number}");
        }

        /// <summary>
        /// 绘制字典摘要(只读)
        /// </summary>
        private void DrawDictionarySummary(Dictionary<int, int> dict)
        {
            if (dict == null)
            {
                GUILayout.Label("空", GUILayout.Width(VALUE_WIDTH));
                return;
            }
            GUILayout.Label($"记录 {dict.Count} 条", GUILayout.Width(VALUE_WIDTH));
        }

        internal static IUndoableCommand ReferenceChange(Scenario scenario, City city, string field,
            SangoObject choice, out string message)
        {
            message = null;
            if (scenario == null || city == null) return null;
            int id = choice?.Id ?? 0;
            switch (field)
            {
                case nameof(City.BelongForceId):
                case nameof(City.BelongCorpsId):
                {
                    var corps = field == nameof(City.BelongCorpsId) ? choice as Corps : MapEditor.ResolveCityCorps(scenario, city, id);
                    if (id > 0 && (corps == null || corps.BelongForce == null))
                    {
                        message = "没有可用的军团，请先在剧本中设置军团归属";
                        return null;
                    }
                    if (city.BelongCorpsId == (corps?.Id ?? 0) && city.BelongForceId == (corps?.BelongForceId ?? 0)) return null;
                    return new MapEditor.CityOwnerChange(scenario, city, corps);
                }
                case nameof(City.BelongCityId):
                {
                    if (!(choice is City next) || next == city || !next.IsCity() || city.IsCity()) return null;
                    var old = city.BelongCity;
                    int previous = city.BelongCityId;
                    if (old == next && previous == id) return null;
                    return new CityBrush.Change("更改关港归属",
                        () => MapEditor.SetParent(city, next, id),
                        () => MapEditor.SetParent(city, old, previous));
                }
                case nameof(City.BuildingTypeId):
                {
                    if (!(choice is BuildingType next) || !CompatibleType(city, next) || city.BuildingTypeId == id) return null;
                    int previous = city.BuildingTypeId;
                    var old = scenario.CommonData?.BuildingTypes?.Get(previous);
                    return new CityBrush.Change("更改建筑类型", () =>
                    {
                        city.BuildingType = next;
                        (city.Render as EditorBuildingRender)?.UpdateInfo();
                    }, () =>
                    {
                        city.BuildingType = old;
                        city.BuildingTypeId = previous;
                        (city.Render as EditorBuildingRender)?.UpdateInfo();
                    });
                }
                case nameof(City.CityLevelTypeId):
                {
                    if (!(choice is CityLevelType next) || city.CityLevelTypeId == id) return null;
                    int previous = city.CityLevelTypeId;
                    var old = scenario.CommonData?.CityLevelTypes?.Get(previous);
                    return new CityBrush.Change("更改城市等级", () =>
                    {
                        city.CityLevelType = next;
                        (city.Render as EditorBuildingRender)?.UpdateInfo();
                    }, () =>
                    {
                        city.CityLevelType = old;
                        city.CityLevelTypeId = previous;
                        (city.Render as EditorBuildingRender)?.UpdateInfo();
                    });
                }
                case nameof(City.ProvinceId):
                {
                    int previous = city.ProvinceId;
                    if (previous == id) return null;
                    var old = city.province;
                    return new CityBrush.Change("更改所属州",
                        () => city.province = choice as Province,
                        () => { city.province = old; city.ProvinceId = previous; });
                }
                default: return null;
            }
        }

        void Apply(IUndoableCommand command)
        {
            if (undoRedoManager != null) undoRedoManager.AddCommand(command, true);
            else command.Execute();
        }

        private void CreateEditCommand(string propertyName, object oldValue, object newValue, string actionName)
        {
            var city = selectedCity;
            var command = new CityEditCommand(city, propertyName, oldValue, newValue, actionName);
            Apply(new CityBrush.Change(actionName,
                () => { command.Execute(); (city.Render as EditorBuildingRender)?.UpdateInfo(); },
                () => { command.Undo(); (city.Render as EditorBuildingRender)?.UpdateInfo(); }));
        }

        // ==================== 辅助方法 ====================

        /// <summary>
        /// 收集城市类所有带[JsonProperty]标记的字段和属性,并按显示顺序排序
        /// </summary>
        private static MemberInfo[] CollectJsonMembers()
        {
            Type type = typeof(City);
            List<MemberInfo> members = new List<MemberInfo>();

            // 收集带[JsonProperty]标记的字段(含私有字段)
            FieldInfo[] fields = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            foreach (FieldInfo field in fields)
            {
                if (field.GetCustomAttribute<JsonPropertyAttribute>() != null)
                {
                    members.Add(field);
                }
            }

            // 收集带[JsonProperty]标记的属性
            PropertyInfo[] properties = type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            foreach (PropertyInfo property in properties)
            {
                if (property.GetCustomAttribute<JsonPropertyAttribute>() != null)
                {
                    members.Add(property);
                }
            }

            // 按FieldOrder定义顺序排序,未定义的排最后
            members.Sort(CompareMemberOrder);
            return members.ToArray();
        }

        /// <summary>
        /// 成员排序比较器
        /// </summary>
        private static int CompareMemberOrder(MemberInfo a, MemberInfo b)
        {
            int indexA = GetOrderIndex(a.Name);
            int indexB = GetOrderIndex(b.Name);
            if (indexA != indexB)
            {
                return indexA.CompareTo(indexB);
            }
            return string.Compare(a.Name, b.Name, StringComparison.Ordinal);
        }

        /// <summary>
        /// 获取字段名在FieldOrder中的顺序下标
        /// </summary>
        private static int GetOrderIndex(string fieldName)
        {
            for (int i = 0; i < FieldOrder.Length; i++)
            {
                if (FieldOrder[i] == fieldName)
                {
                    return i;
                }
            }
            return int.MaxValue;
        }

        /// <summary>
        /// 获取成员对应的分组标题(按声明类型分组)
        /// </summary>
        private static string GetGroupTitle(MemberInfo member)
        {
            if (member.DeclaringType == typeof(SangoObject))
            {
                return "基础信息";
            }
            if (member.DeclaringType == typeof(BuildingBase))
            {
                return "建筑属性";
            }
            if (member.DeclaringType == typeof(City))
            {
                return "城市属性";
            }
            return member.DeclaringType != null ? member.DeclaringType.Name : "其他";
        }

        /// <summary>
        /// 获取成员的中文显示名
        /// </summary>
        private string GetDisplayName(MemberInfo member)
        {
            if (FieldDisplayNames.TryGetValue(member.Name, out string displayName))
            {
                return displayName;
            }
            return member.Name;
        }

        /// <summary>
        /// 获取整型字段的取值范围
        /// </summary>
        private static Vector2Int GetIntRange(string fieldName)
        {
            if (FieldIntRanges.TryGetValue(fieldName, out Vector2Int range))
            {
                return range;
            }
            return new Vector2Int(-100000000, 100000000);
        }

        /// <summary>
        /// 获取浮点字段的取值范围
        /// </summary>
        private static Vector2 GetFloatRange(string fieldName)
        {
            if (FieldFloatRanges.TryGetValue(fieldName, out Vector2 range))
            {
                return range;
            }
            return new Vector2(-100000000f, 100000000f);
        }

        /// <summary>
        /// 获取成员类型
        /// </summary>
        private static Type GetMemberType(MemberInfo member)
        {
            if (member is FieldInfo field)
            {
                return field.FieldType;
            }
            if (member is PropertyInfo property)
            {
                return property.PropertyType;
            }
            return typeof(object);
        }

        /// <summary>
        /// 读取成员值
        /// </summary>
        private static object GetValue(MemberInfo member, object target)
        {
            if (member is FieldInfo field)
            {
                return field.GetValue(target);
            }
            if (member is PropertyInfo property)
            {
                return property.GetValue(target, null);
            }
            return null;
        }

        /// <summary>
        /// 关闭窗口
        /// </summary>
        private void CloseWindow()
        {
            if (SelectionChanged == null && selectedCity != null && selectedCity.Render != null)
            {
                selectedCity.Render.SetFlash(false);
            }
            visible = false;
            Destroy(gameObject);
        }
    }
}
