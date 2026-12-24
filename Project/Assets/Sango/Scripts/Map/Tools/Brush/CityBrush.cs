using Sango.Core;
using Sango.Render;
using Sango.Tools.UndoRedo;
using System.Collections.Generic;
using UnityEngine;

namespace Sango.Tools
{
    /// <summary>
    /// 城市编辑笔刷
    /// 支持城池、关卡、港口的添加、选择、删除和邻接关系编辑
    /// </summary>
    public class CityBrush : BrushBase
    {
        /// <summary>
        /// 城市类型枚举
        /// </summary>
        public enum CityType
        {
            /// <summary>
            /// 城池
            /// </summary>
            City,
            /// <summary>
            /// 关卡
            /// </summary>
            Gate,
            /// <summary>
            /// 港口
            /// </summary>
            Port
        }

        /// <summary>
        /// 城市类型对应的模型类型
        /// </summary>
        private Dictionary<CityType, int> cityTypeToModelType = new Dictionary<CityType, int>()
        {
            { CityType.City, 1 },
            { CityType.Gate, 2 },
            { CityType.Port, 3 }
        };

        /// <summary>
        /// 城市邻接关系编辑命令
        /// </summary>
        public class CityNeighborEditCommand : IUndoableCommand
        {
            readonly City first, second;
            readonly int oldFirst, oldSecond, newFirst, newSecond;
            public string Description { get; }

            public CityNeighborEditCommand(MapEditor editor, City city1, City city2, bool isAdd, string actionName)
            {
                first = city1;
                second = city2;
                Description = actionName;
                oldFirst = first.NeighborList.objects.IndexOf(second);
                oldSecond = second.NeighborList.objects.IndexOf(first);
                newFirst = !isAdd ? -1 : oldFirst >= 0 ? oldFirst : first.NeighborList.Count;
                newSecond = !isAdd ? -1 : oldSecond >= 0 ? oldSecond : second.NeighborList.Count;
            }

            public void Execute() => Redo();
            public void Redo() => Apply(newFirst, newSecond);
            public void Undo() => Apply(oldFirst, oldSecond);
            public void Destroy() { }

            void Apply(int a, int b)
            {
                MapEditor.SetNeighbor(first, second, a);
                MapEditor.SetNeighbor(second, first, b);
            }
        }

        /// <summary>
        /// 当前选中的城市
        /// </summary>
        private City selectedCity = null;

        /// <summary>
        /// 工具栏标题数组
        /// </summary>
        private string[] toolbarTitle = new string[] { "属性", "创建", "移动", "连接", "附属",/* "区域", "地格" */};

        public enum CityEditorType : int
        {
            None = 0,
            Create,
            Move,
            Connect,
            Belong,
            Area,
            Grid
        }

        private CityEditorType controlType = CityEditorType.None;

        /// <summary>
        /// 是否正在连接城市
        /// </summary>
        private bool isConnecting = false;

        /// <summary>
        /// 是否正在
        /// </summary>
        private bool confirmDelete;

        /// <summary>
        /// 连接起始城市
        /// </summary>
        private City connectStartCity = null;

        /// <summary>
        /// 线路渲染器列表
        /// </summary>
        readonly List<LineRenderer> lineRenderers = new List<LineRenderer>();
        int activeLines;

        /// <summary>
        /// 属性编辑器窗口
        /// </summary>
        private CityPropertyEditorWindow propertyEditorWindow = null;

        /// <summary>
        /// 连接提示信息
        /// </summary>
        private string connectHint = "";

        /// <summary>
        /// 当前城市类型
        /// </summary>
        private CityType currentCityType = CityType.City;

        /// <summary>
        /// 城市类型名称数组
        /// </summary>
        private string[] cityTypeNames = { "城池", "关卡", "港口" };

        /// <summary>
        /// 当前选中的模型配置
        /// </summary>
        private ModelConfig selectedModelConfig = null;

        /// <summary>
        /// 当前预览模型
        /// </summary>
        private GameObject previewModel = null;

        /// <summary>
        /// 当前城市类型对应的模型列表
        /// </summary>
        private List<ModelConfig> currentModelList = new List<ModelConfig>();

        /// <summary>
        /// 滚动位置
        /// </summary>
        private int modelPage;

        public CityBrush(MapEditor e) : base(e)
        {
            UpdateModelList();
        }

        /// <summary>
        /// 根据当前城市类型更新模型列表
        /// </summary>
        private void UpdateModelList()
        {
            currentModelList.Clear();
            int modelType = cityTypeToModelType[currentCityType];
            GameData.Instance?.ModelConfigs?.ForEach(config =>
            {
                if (config.modelType == modelType)
                {
                    currentModelList.Add(config);
                }
            });
        }

        public override void OnBrushTypeChange()
        {
            ClearLineRenderers();
        }

        public override void OnSeasonChanged(int curSeason)
        {
        }

        public override void Clear()
        {
            if (selectedCity != null && selectedCity.Render != null)
            {
                selectedCity.Render.SetFlash(false);
            }
            selectedCity = null;
            confirmDelete = false;
            editor.undoRedoManager.HistoryChanged -= RefreshConnections;
            isConnecting = false;
            connectStartCity = null;
            ClearLineRenderers();
            ClosePropertyEditorWindow();
            ClearPreviewModel();
            controlType = CityEditorType.None;
        }

        /// <summary>
        /// 清理预览模型
        /// </summary>
        private void ClearPreviewModel()
        {
            if (previewModel != null)
            {
                PoolManager.Recycle(previewModel);
                previewModel.SetActive(false);
                previewModel = null;
            }
            selectedModelConfig = null;
        }

        /// <summary>
        /// 选择城市模型
        /// </summary>
        /// <param name="config">模型配置</param>
        public void SelectModel(ModelConfig config)
        {
            ClearPreviewModel();
            selectedModelConfig = config;
            previewModel = PoolManager.Create(selectedModelConfig.model);
            if (previewModel != null)
            {
                previewModel.transform.SetParent(null);
                previewModel.SetActive(true);
            }
        }

        /// <summary>
        /// 关闭属性编辑器窗口
        /// </summary>
        private void ClosePropertyEditorWindow()
        {
            if (propertyEditorWindow != null)
            {
                propertyEditorWindow.visible = false;
                EditorWindow.RemoveWindow(propertyEditorWindow);
                propertyEditorWindow = null;
            }
        }

        void CreateCity(Vector3 center)
        {
            if (selectedModelConfig == null) return;
            var common = editor.scenario.CommonData;
            var pos = editor.map.PositionToCoords(center);
            if (!MapEditor.CanPlaceCity(editor.scenario, editor.map.mapGrid, pos.x, pos.y))
            {
                editor.autoSave?.ShowSaveNotification("请选择空闲的地图格");
                return;
            }

            City city;
            BuildingType type;
            switch (currentCityType)
            {
                case CityType.Gate:
                    city = new Gate();
                    type = common?.BuildingTypes?.Get(2);
                    break;
                case CityType.Port:
                    city = new Port();
                    type = common?.BuildingTypes?.Get(3);
                    break;
                default:
                    city = new City { troopsLimit = 100000, storeLimit = 400000, goldLimit = 100000, foodLimit = 1000000 };
                    type = common?.BuildingTypes?.Find(x => x != null && x.kind == selectedModelConfig.modelKind);
                    break;
            }
            var level = common?.CityLevelTypes?.Get(1);
            if (type == null || level == null)
            {
                editor.autoSave?.ShowSaveNotification("剧本缺少建筑类型或城市等级");
                return;
            }
            city.BuildingType = type;
            city.CityLevelType = level;
            city.x = pos.x;
            city.y = pos.y;
            city.model = selectedModelConfig.model;
            if (currentCityType != CityType.City)
            {
                var parent = MapEditor.NearestParent(editor.scenario, pos.x, pos.y);
                if (parent == null)
                {
                    editor.autoSave?.ShowSaveNotification("请先创建一座城市，再添加关港");
                    return;
                }
                MapEditor.SetParent(city, parent, parent.Id);
            }
            editor.scenario.citySet.Add(city);
            city.Name = $"[{city.Id}]{selectedModelConfig.Name}";
            city.Render = new EditorBuildingRender(city);
            editor.undoRedoManager.AddCommand(new Change("创建城池", () => RestoreCity(city), () => RemoveCity(city)));
            if (!editor.AlternateHeld) ClearPreviewModel();
        }

        public override void Modify(Vector3 center, MapEditor editor)
        {
            if (editor?.scenario?.citySet == null) return;
            confirmDelete = false;
            switch (controlType)
            {
                case CityEditorType.None:
                    selectedCity?.Render?.SetFlash(false);
                    selectedCity = GetCityAtPosition(center);
                    if (propertyEditorWindow != null) propertyEditorWindow.SetCity(selectedCity);
                    else selectedCity?.Render?.SetFlash(true);
                    break;
                case CityEditorType.Create:
                    CreateCity(center);
                    break;
                case CityEditorType.Connect:
                    {
                        City city = GetCityAtPosition(center);
                        if (city != null)
                        {
                            if (isConnecting && connectStartCity != null)
                            {
                                if (connectStartCity != city)
                                {
                                    bool isNeighbor = connectStartCity.NeighborList.Contains(city) && city.NeighborList.Contains(connectStartCity);
                                    if (!isNeighbor)
                                    {
                                        CityNeighborEditCommand command = new CityNeighborEditCommand(editor, connectStartCity, city, true, $"添加邻接城市: {connectStartCity.Name} - {city.Name}");
                                        editor.undoRedoManager.AddCommand(command, true);
                                        connectHint = $"添加邻接城市: {connectStartCity.Name} - {city.Name}";
                                        Sango.Log.Info($"添加邻接城市: {connectStartCity.Name} - {city.Name}");

                                    }
                                    else
                                    {
                                        connectHint = $"城市 {city.Name} 已经是 {connectStartCity.Name} 的邻接城市";
                                        Sango.Log.Warning($"城市 {city.Name} 已经是 {connectStartCity.Name} 的邻接城市");
                                    }
                                }
                                isConnecting = false;
                                connectStartCity = null;
                            }
                            else
                            {
                                if (selectedCity != null && selectedCity.Render != null)
                                {
                                    selectedCity.Render.SetFlash(false);
                                }
                                selectedCity = city;
                                if (selectedCity != null && selectedCity.Render != null)
                                {
                                    selectedCity.Render.SetFlash(true);
                                }
                                Sango.Log.Info($"选中城市: {city.Name}");
                            }
                        }
                        break;
                    }
                case CityEditorType.Move:
                    {
                        if (selectedCity == null)
                        {
                            selectedCity = GetCityAtPosition(center);
                            if (selectedCity != null && selectedCity.Render != null)
                            {
                                selectedCity.Render.SetFlash(true);
                            }
                        }
                        else
                        {
                            var city = selectedCity;
                            var old = new Vector2Int(city.x, city.y);
                            var dest = editor.map.PositionToCoords(center);
                            if (!MapEditor.CanPlaceCity(editor.scenario, editor.map.mapGrid, dest.x, dest.y, city))
                            {
                                editor.autoSave?.ShowSaveNotification("请选择空闲的地图格");
                                return;
                            }
                            if (old != dest)
                                editor.undoRedoManager.AddCommand(new Change("移动城池",
                                    () => MoveCity(city, dest), () => MoveCity(city, old)), true);
                            if (selectedCity != null && selectedCity.Render != null)
                            {
                                selectedCity.Render.SetFlash(false);
                            }
                            selectedCity = null;
                        }
                    }
                    break;
                case CityEditorType.Belong:
                    {
                        City city = GetCityAtPosition(center);
                        if (city != null)
                        {
                            if (isConnecting && connectStartCity != null)
                            {
                                if (connectStartCity != city)
                                {
                                    if (connectStartCity.IsCity() == city.IsCity())
                                    {
                                        connectHint = $"请选择一座城市和一个关港";
                                        return;
                                    }

                                    City port = connectStartCity.IsCity() ? city : connectStartCity;
                                    City parent = connectStartCity.IsCity() ? connectStartCity : city;
                                    City old = port.BelongCity;
                                    int oldId = port.BelongCityId;
                                    if (old != parent || oldId != parent.Id)
                                        editor.undoRedoManager.AddCommand(new Change("调整归属",
                                        () => MapEditor.SetParent(port, parent, parent.Id),
                                        () => MapEditor.SetParent(port, old, oldId)), true);
                                }
                                isConnecting = false;
                                connectStartCity = null;
                                connectHint = "已更新归属";
                            }
                            else
                            {
                                if (selectedCity != null && selectedCity.Render != null)
                                {
                                    selectedCity.Render.SetFlash(false);
                                }
                                selectedCity = city;
                                if (selectedCity != null && selectedCity.Render != null)
                                {
                                    selectedCity.Render.SetFlash(true);
                                }
                                Sango.Log.Info($"选中城市: {city.Name}");
                            }
                        }
                        break;
                    }
            }
        }

        public override void OnGUI()
        {
            if (editor.scenario == null) return;
            MapEditor.DrawSection("城池与关港");
            var mode = (CityEditorType)GUILayout.SelectionGrid((int)controlType, toolbarTitle, 3, GUILayout.Height(80));
            if (mode != controlType)
            {
                ClosePropertyEditorWindow();
                ClearPreviewModel();
                connectStartCity = null;
                connectHint = "";
                isConnecting = confirmDelete = false;
                controlType = mode;
                editor.SetModelSelectionMod(false);
                RefreshConnections();
            }
            if (mode == CityEditorType.Create)
            {
                var type = (CityType)GUILayout.SelectionGrid((int)currentCityType, cityTypeNames, 3);
                if (type != currentCityType)
                {
                    currentCityType = type;
                    UpdateModelList();
                    ClearPreviewModel();
                    modelPage = 0;
                }
                MapEditor.DrawSection(selectedModelConfig == null ? "选择模型" : "待放置  " + selectedModelConfig.Name);
                int last = Mathf.Max(0, (currentModelList.Count - 1) / 8);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("上一页")) modelPage = Mathf.Max(0, modelPage - 1);
                GUILayout.Label($"{modelPage + 1} / {last + 1}");
                if (GUILayout.Button("下一页")) modelPage = Mathf.Min(last, modelPage + 1);
                GUILayout.EndHorizontal();
                for (int i = modelPage * 8; i < Mathf.Min(modelPage * 8 + 8, currentModelList.Count); i++)
                    if (GUILayout.Button(currentModelList[i].Name)) SelectModel(currentModelList[i]);
                return;
            }
            if (mode == CityEditorType.None && GUILayout.Button("编辑城池属性")) OpenPropertyEditorWindow();
            if (selectedCity == null) { GUILayout.Label("点按地图上的城池或关港进行选择。"); return; }
            MapEditor.DrawSection(selectedCity.Name);
            if (mode == CityEditorType.Move)
            {
                GUILayout.Label("点按新的位置完成移动。");
                return;
            }
            if (mode == CityEditorType.None)
            {
                if (GUILayout.Button(confirmDelete ? "确认删除所选城池" : "删除城池"))
                {
                    if (confirmDelete) DeleteSelected();
                    else confirmDelete = true;
                }
                return;
            }
            if (GUILayout.Button(mode == CityEditorType.Connect ? "连接到另一座城池" : "更改关港归属"))
            {
                isConnecting = true;
                connectStartCity = selectedCity;
                connectHint = "请点按目标城池或关港";
            }
            if (!string.IsNullOrEmpty(connectHint)) GUILayout.Label(connectHint);
            if (mode != CityEditorType.Connect) return;
            MapEditor.DrawSection("邻接城市");
            for (int i = 0; i < selectedCity.NeighborList.Count; i++)
            {
                var other = selectedCity.NeighborList[i];
                if (other == null) continue;
                GUILayout.BeginHorizontal();
                GUILayout.Label(other.Name);
                if (GUILayout.Button("移除", GUILayout.Width(76)))
                    editor.undoRedoManager.AddCommand(new CityNeighborEditCommand(editor, selectedCity, other, false,
                        "移除连接  " + other.Name), true);
                GUILayout.EndHorizontal();
            }
        }

        private void OpenPropertyEditorWindow()
        {
            if (propertyEditorWindow == null)
            {
                propertyEditorWindow = EditorWindow.AddWindow<CityPropertyEditorWindow>(1102, new UnityEngine.Rect(0, 0, 400, 600), null, "城市属性编辑") as CityPropertyEditorWindow;
                propertyEditorWindow.SelectionChanged = city =>
                {
                    selectedCity = city;
                    connectStartCity = null;
                    isConnecting = confirmDelete = false;
                };
                propertyEditorWindow.Initialize(editor.scenario, editor.undoRedoManager, selectedCity);
            }
            else
            {
                propertyEditorWindow.SetCity(selectedCity);
                propertyEditorWindow.visible = true;
            }
        }

        public override void OnEnter()
        {
            editor.undoRedoManager.HistoryChanged -= RefreshConnections;
            editor.undoRedoManager.HistoryChanged += RefreshConnections;
            RefreshConnections();
        }

        internal void InspectConnections(City city)
        {
            controlType = CityEditorType.Connect;
            selectedCity = city;
            selectedCity?.Render?.SetFlash(true);
            RefreshConnections();
        }

        void RefreshConnections()
        {
            if (controlType == CityEditorType.Connect || controlType == CityEditorType.Belong)
                CreateLineRenderers(controlType == CityEditorType.Connect);
            else ClearLineRenderers();
        }

        void MoveCity(City city, Vector2Int dest)
        {
            city.x = dest.x;
            city.y = dest.y;
            (city.Render as EditorBuildingRender)?.RefreshPose();
        }

        void RestoreCity(City city)
        {
            editor.scenario.citySet.Add(city);
            MapEditor.SetParent(city, city.BelongCity, city.BelongCityId);
            city.Render = new EditorBuildingRender(city);
        }

        void RemoveCity(City city)
        {
            if (city == selectedCity) selectedCity = null;
            if (city == connectStartCity) { connectStartCity = null; isConnecting = false; }
            confirmDelete = false;
            ClosePropertyEditorWindow();
            city.BelongCity?.subCities.Remove(city);
            editor.scenario.citySet.Remove(city);
            city.Render?.Clear();
            city.Render = null;
        }

        void DeleteSelected()
        {
            confirmDelete = false;
            City city = selectedCity;
            string reason = MapEditor.CityDeletionBlocker(editor.scenario, city);
            if (reason != null)
            {
                editor.autoSave?.ShowSaveNotification(reason);
                return;
            }
            var neighbors = new List<(City city, int index)>();
            var ports = new List<(City port, City replacement)>();
            foreach (City other in editor.scenario.citySet)
            {
                if (other == null || other == city) continue;
                int index = other.NeighborList.objects.IndexOf(city);
                if (index >= 0) neighbors.Add((other, index));
                if (other.BelongCityId != city.Id) continue;
                var nearest = MapEditor.NearestParent(editor.scenario, other.x, other.y, city);
                if (nearest == null)
                {
                    editor.autoSave?.ShowSaveNotification("请先为关港指定其他归属城市");
                    return;
                }
                ports.Add((other, nearest));
            }
            editor.undoRedoManager.AddCommand(new Change("删除城池", () =>
            {
                foreach (var n in neighbors) MapEditor.SetNeighbor(n.city, city, -1);
                foreach (var p in ports) MapEditor.SetParent(p.port, p.replacement, p.replacement.Id);
                RemoveCity(city);
            }, () =>
            {
                RestoreCity(city);
                foreach (var n in neighbors) MapEditor.SetNeighbor(n.city, city, n.index);
                foreach (var p in ports) MapEditor.SetParent(p.port, city, city.Id);
            }), true);
        }

        internal sealed class Change : IUndoableCommand
        {
            readonly System.Action apply, revert;
            public string Description { get; }
            public Change(string title, System.Action apply, System.Action revert)
            {
                Description = title;
                this.apply = apply;
                this.revert = revert;
            }
            public void Execute() => apply();
            public void Undo() => revert();
            public void Redo() => apply();
            public void Destroy() { }
        }

        public override void Update()
        {
            if (editor.scenario?.citySet == null) return;
            if (Input.GetMouseButtonDown(1)) { Clear(); OnEnter(); return; }
            if (Input.GetKeyDown(KeyCode.Delete) && selectedCity != null && propertyEditorWindow == null && GUIUtility.keyboardControl == 0)
            {
                DeleteSelected();
                return;
            }
            if (controlType == CityEditorType.Create || (controlType == CityEditorType.Move && selectedCity != null))
            {
                if (!editor.TryGetTerrainPoint(out var point)) return;
                if (previewModel)
                {
                    var coords = editor.map.PositionToCoords(point);
                    previewModel.transform.position = editor.map.CoordsToPosition(coords.x, coords.y);
                }
                if (editor.PointerPressed) Modify(point, editor);
                return;
            }
            if (!editor.PointerPressed) return;
            confirmDelete = false;
            var ray = Camera.main.ScreenPointToRay(editor.PointerPosition);
            if (Physics.Raycast(ray, out var hit, editor.map.showLimitLength + 2000, editor.rayCastObjectLayer))
                Modify(hit.point, editor);
            else if (editor.TryGetTerrainPoint(out var terrain)) Modify(terrain, editor);
        }

        City GetCityAtPosition(Vector3 position)
        {
            City nearest = null;
            float best = editor.map.mapGrid.gridSize * (MapEditor.TouchMode ? 1.35f : .8f);
            best *= best;
            foreach (City city in editor.scenario.citySet)
            {
                if (city == null) continue;
                var obj = city.Render?.MapObject;
                var delta = (obj ? obj.position : editor.map.CoordsToPosition(city.x, city.y)) - position;
                float d = delta.x * delta.x + delta.z * delta.z;
                if (d < best) { best = d; nearest = city; }
            }
            return nearest;
        }

        // 定义100个常用颜色
        Color32[] colorLibrary = new Color32[]
        {
                new Color32(255, 0, 0, 255),     // 红色
                new Color32(0, 0, 255, 255),     // 蓝色
                new Color32(0, 255, 0, 255),     // 绿色
                new Color32(255, 255, 0, 255),   // 黄色
                new Color32(255, 0, 255, 255),   // 洋红色
                new Color32(0, 255, 255, 255),   // 青色
                new Color32(255, 165, 0, 255),   // 橙色
                new Color32(128, 0, 128, 255),   // 紫色
                new Color32(0, 128, 128, 255),   // 蓝绿色
                new Color32(128, 128, 0, 255),   // 橄榄色
                new Color32(128, 0, 0, 255),     // 栗色
                new Color32(0, 128, 0, 255),     // 深绿色
                new Color32(0, 0, 128, 255),     // 深蓝色
                new Color32(192, 192, 192, 255), // 银色
                new Color32(128, 128, 128, 255), // 灰色
                new Color32(255, 192, 203, 255), // 粉色
                new Color32(240, 230, 140, 255), // 卡其色
                new Color32(143, 188, 143, 255), // 暗海绿色
                new Color32(70, 130, 180, 255),  // 钢蓝色
                new Color32(221, 160, 221, 255), // 李子色
                new Color32(255, 69, 0, 255),    // 橙红色
                new Color32(255, 215, 0, 255),   // 金色
                new Color32(0, 250, 154, 255),   // 中春绿色
                new Color32(138, 43, 226, 255),  // 蓝紫色
                new Color32(255, 20, 147, 255),  // 深粉色
                new Color32(0, 191, 255, 255),   // 深天蓝色
                new Color32(127, 255, 212, 255), // 中绿松石色
                new Color32(210, 105, 30, 255),  // 巧克力色
                new Color32(255, 127, 80, 255),  // 珊瑚色
                new Color32(32, 178, 170, 255),  // 暗青色
                new Color32(255, 228, 181, 255), // 菊苣色
                new Color32(0, 255, 127, 255),   // 春绿色
                new Color32(240, 128, 128, 255), // 浅珊瑚色
                new Color32(72, 61, 139, 255),   // 暗石板蓝
                new Color32(100, 149, 237, 255), // 矢车菊蓝
                new Color32(107, 142, 35, 255),  // 深卡其色
                new Color32(255, 99, 71, 255),   // 番茄色
                new Color32(152, 251, 152, 255), // 浅绿色
                new Color32(135, 206, 235, 255), // 天蓝色
                new Color32(244, 164, 96, 255),  // 沙褐色
                new Color32(218, 112, 214, 255), // 兰花色
                new Color32(189, 183, 107, 255), // 暗金色
                new Color32(255, 222, 173, 255), // 小麦色
                new Color32(233, 150, 122, 255), // 深鲑鱼色
                new Color32(255, 248, 220, 255), // 玉米色
                new Color32(250, 128, 114, 255), // 鲑鱼色
                new Color32(211, 211, 211, 255), // 浅灰色
                new Color32(190, 190, 190, 255), // 亮灰色
                new Color32(238, 232, 170, 255), // 帕洛米诺色
                new Color32(173, 255, 47, 255),  // 绿黄色
                new Color32(255, 218, 185, 255), // 粉珊瑚色
                new Color32(0, 255, 255, 255),   // 青色
                new Color32(255, 255, 255, 255), // 白色
                new Color32(0, 0, 0, 255),       // 黑色
                new Color32(255, 255, 0, 255),   // 黄色
                new Color32(255, 0, 255, 255),   // 洋红色
                new Color32(0, 255, 255, 255),   // 青色
                new Color32(255, 165, 0, 255),   // 橙色
                new Color32(128, 0, 128, 255),   // 紫色
                new Color32(0, 128, 128, 255),   // 蓝绿色
                new Color32(128, 128, 0, 255),   // 橄榄色
                new Color32(128, 0, 0, 255),     // 栗色
                new Color32(0, 128, 0, 255),     // 深绿色
                new Color32(0, 0, 128, 255),     // 深蓝色
                new Color32(192, 192, 192, 255), // 银色
                new Color32(128, 128, 128, 255), // 灰色
                new Color32(255, 192, 203, 255), // 粉色
                new Color32(240, 230, 140, 255), // 卡其色
                new Color32(143, 188, 143, 255), // 暗海绿色
                new Color32(70, 130, 180, 255),  // 钢蓝色
                new Color32(221, 160, 221, 255), // 李子色
                new Color32(255, 69, 0, 255),    // 橙红色
                new Color32(255, 215, 0, 255),   // 金色
                new Color32(0, 250, 154, 255),   // 中春绿色
                new Color32(138, 43, 226, 255),  // 蓝紫色
                new Color32(255, 20, 147, 255),  // 深粉色
                new Color32(0, 191, 255, 255),   // 深天蓝色
                new Color32(127, 255, 212, 255), // 中绿松石色
                new Color32(210, 105, 30, 255),  // 巧克力色
                new Color32(255, 127, 80, 255),  // 珊瑚色
                new Color32(32, 178, 170, 255),  // 暗青色
                new Color32(255, 228, 181, 255), // 菊苣色
                new Color32(0, 255, 127, 255),   // 春绿色
                new Color32(240, 128, 128, 255), // 浅珊瑚色
                new Color32(72, 61, 139, 255),   // 暗石板蓝
                new Color32(100, 149, 237, 255), // 矢车菊蓝
                new Color32(107, 142, 35, 255),  // 深卡其色
                new Color32(255, 99, 71, 255),   // 番茄色
                new Color32(152, 251, 152, 255), // 浅绿色
                new Color32(135, 206, 235, 255), // 天蓝色
                new Color32(244, 164, 96, 255),  // 沙褐色
                new Color32(218, 112, 214, 255), // 兰花色
                new Color32(189, 183, 107, 255), // 暗金色
                new Color32(255, 222, 173, 255), // 小麦色
                new Color32(233, 150, 122, 255), // 深鲑鱼色
                new Color32(255, 248, 220, 255), // 玉米色
                new Color32(250, 128, 114, 255), // 鲑鱼色
                new Color32(211, 211, 211, 255), // 浅灰色
                new Color32(190, 190, 190, 255), // 亮灰色
                new Color32(238, 232, 170, 255), // 帕洛米诺色
                new Color32(173, 255, 47, 255),  // 绿黄色
                new Color32(255, 218, 185, 255), // 粉珊瑚色
                new Color32(0, 255, 255, 255),   // 青色
        };


        readonly HashSet<(int, int)> connections = new HashSet<(int, int)>();
        Material lineMaterial;

        void CreateLineRenderers(bool showNeighbor = true)
        {
            if (editor.scenario?.citySet == null) { ClearLineRenderers(); return; }
            connections.Clear();
            activeLines = 0;
            if (!lineMaterial)
            {
                var shader = Shader.Find("Sango/Particles/Alpha Blended") ?? Shader.Find("Unlit/Color");
                if (shader == null) return;
                lineMaterial = new Material(shader) { renderQueue = 4000 };
                lineMaterial.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Disabled);
            }
            foreach (City city in editor.scenario.citySet)
            {
                if (city?.Render?.MapObject == null) continue;
                if (showNeighbor)
                {
                    foreach (City neighbor in city.NeighborList) DrawLink(city, neighbor);
                }
                else if (!city.IsCity())
                    DrawLink(city, editor.scenario.citySet.Get(city.BelongCityId));
            }
            for (int i = activeLines; i < lineRenderers.Count; i++) lineRenderers[i].enabled = false;
        }

        void DrawLink(City a, City b)
        {
            if (b?.Render?.MapObject == null || a == b ||
                !connections.Add((Mathf.Min(a.Id, b.Id), Mathf.Max(a.Id, b.Id)))) return;
            if (activeLines == lineRenderers.Count)
                lineRenderers.Add(new GameObject("City link").AddComponent<LineRenderer>());
            var line = lineRenderers[activeLines++];
            line.enabled = true;
            line.sharedMaterial = lineMaterial;
            line.startColor = colorLibrary[a.Id % colorLibrary.Length];
            line.endColor = colorLibrary[b.Id % colorLibrary.Length];
            line.positionCount = 2;
            line.SetPosition(0, a.Render.MapObject.position);
            line.SetPosition(1, b.Render.MapObject.position);
            line.startWidth = line.endWidth = 4;
        }

        void ClearLineRenderers()
        {
            foreach (var obj in lineRenderers)
                if (obj) GameObject.Destroy(obj.gameObject);
            if (lineMaterial) GameObject.Destroy(lineMaterial);
            lineMaterial = null;
            lineRenderers.Clear();
            connections.Clear();
        }
    }
}
