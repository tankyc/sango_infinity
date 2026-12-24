using RTEditor;
using Sango.Manager;
using Sango.Render;
using Sango.Tools.UndoRedo;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Sango.Tools
{
    // One session owns the document, tools, cameras and their subscriptions.
    public partial class MapEditor : Behaviour
    {
        internal enum Tool { Pan, Terrain, Grid, Model, Label, City, Sky, Effect }
        public static bool IsEditOn { get; set; }
        public static Sango.Hexagon.Coord SelectedCoord { get; private set; }
        internal static MapEditor Active { get; private set; }
        internal static bool TouchMode => UnityEngine.Application.isMobilePlatform;
        internal bool IsMapReady { get; private set; }
        public MapRender map;
        public MapData mapData => map.mapData;
        public MapData.VertexData[][] vertexMapData => mapData.vertexDatas;
        public string lastSavedPath { get; set; } = "";
        public Sango.Core.Scenario scenario { get; private set; }
        public UndoRedoManager undoRedoManager { get; private set; }
        public MapEditorAutoSave autoSave { get; private set; }
        public MapEditorWindows windows { get; private set; }
        public OperationHistoryWindow operationHistoryWindow { get; private set; }
        public TerrainBrush terrain_brush { get; private set; }
        internal GridBrush grid_brush { get; private set; }
        internal ModelBrush model_brush { get; private set; }
        internal MapLabelBrush mapLabel_brush { get; private set; }
        internal CityBrush city_brush { get; private set; }
        internal SkyBrush skyBrush { get; private set; }
        internal MapEffectBrush effectBrush { get; private set; }
        internal bool ModelInputBlocked => tool != Tool.Model || !IsMapReady || windows.IsModalOpen ||
            Confirming || EditingText || drawer == Drawer.File || drawer == Drawer.View || GUIUtility.keyboardControl != 0 ||
            IsPointerOverUI();
        public BrushBase[] brushes { get; private set; }
        public bool ViewIs311Camera { get; private set; } = true;
        internal int rayCastLayer, rayCastObjectLayer;
        Sango.ScenarioMaker.ScenarioMakerWindow scenarioMakerWindow;
        Tool tool;
        // The desktop transform gizmo and city placement can write transforms directly.
        internal bool CanReuseModelView => IsMapReady && (tool != Tool.Model || TouchMode) && tool != Tool.City;
        Camera originalCamera, sceneCamera;
        internal Camera SceneCamera => sceneCamera;
        GameObject runtime, lightObject, post;
        EditorObjectSelection selection;
        EditorUndoRedoSystem transforms;
        int previousFps;
        bool previousDrag, previousFog;
        string pendingName;

        void Awake()
        {
            if (Active && Active != this) { Destroy(gameObject); return; }
            Active = this;
            IsEditOn = true;
            previousFps = UnityEngine.Application.targetFrameRate;
            previousFog = RenderSettings.fog;
            previousDrag = Core.GameController.Instance.DragMoveViewEnabled;
            Core.GameController.Instance.DragMoveViewEnabled = false;
            UnityEngine.Application.targetFrameRate = 60;
            Path.Init();
            Path.AddSearchPath($"{Path.ContentRootPath}/Assets/Map/Default", false);
            map = MapRender.Instance;
            undoRedoManager = new UndoRedoManager();
            terrain_brush = new TerrainBrush(this);
            grid_brush = new GridBrush(this);
            model_brush = new ModelBrush(this);
            mapLabel_brush = new MapLabelBrush(this);
            city_brush = new CityBrush(this);
            skyBrush = new SkyBrush(this);
            effectBrush = new MapEffectBrush(this);
            brushes = new BrushBase[] { terrain_brush, grid_brush, model_brush, mapLabel_brush, city_brush,
                skyBrush, effectBrush };
            operationHistoryWindow = new OperationHistoryWindow(this);
            windows = new MapEditorWindows(this);
            autoSave = new MapEditorAutoSave(this);
            undoRedoManager.HistoryChanged += InvalidateCorrections;
            rayCastLayer = MapLayers.TerrainHitMask;
            rayCastObjectLayer = LayerMask.GetMask("Building", "BuildingNoOutLine");
            originalCamera = Camera.main;
            originalCamera.gameObject.SetActive(false);
            runtime = Instantiate(Resources.Load<GameObject>("New(Singleton)RTEditor.RuntimeEditorApplication"));
            sceneCamera = Camera.main;
            // Draw the map after any base preview cameras. The game UI stays in its overlay stack.
            sceneCamera.depth = 1;
            sceneCamera.GetUniversalAdditionalCameraData().cameraStack.Add(App.Instance.UICamera);
            sceneCamera.farClipPlane = 30000;
            selection = EditorObjectSelection.Instance;
            transforms = EditorUndoRedoSystem.Instance;
            transforms.overrideAction = RegisterUndoRedoAction;
            selection.IsOverUIHandler += IsPointerOverUI;
            AudioManager.Instance.StopBgm();
        }

        void Start()
        {
            if (Active != this) return;
            lightObject = GameObject.Find("Directional Light");
            post = GameObject.Find("post");
            if (lightObject) lightObject.SetActive(false);
            if (post) post.SetActive(false);
            SetModelSelectionMod(false);
            EditorCameraExtend.Instance.enabled = false;
            EditorCameraExtend.Instance.Camera.farClipPlane = 30000;
            Shader.EnableKeyword("SANGO_EDITOR");
            Shader.SetGlobalFloat("_BrushType", 0);
            Shader.SetGlobalFloat("_TerrainTypeShowFlag", 0);
            map.OnMapLoaded += DocumentLoaded;
            LoadLayout();
        }

        public BrushBase CheckBrush() => tool == Tool.Pan ? null : brushes[(int)tool - 1];

        internal void SelectTool(Tool next)
        {
            FinishStroke();
            if (next == tool)
            {
                OpenDrawer(drawer == Drawer.Properties ? Drawer.None : Drawer.Properties);
                return;
            }
            CheckBrush()?.Clear();
            selection.ClearSelection(false);
            tool = next;
            SetModelSelectionMod(next == Tool.Model);
            ResetToolOptions();
            CheckBrush()?.OnEnter();
            OpenDrawer(next == Tool.Pan ? Drawer.None : Drawer.Properties);
        }

        internal void PrepareMapChange()
        {
            ResetCorrections();
            FinishStroke();
            if (IsMapReady) CheckBrush()?.Clear();
            tool = Tool.Pan;
            selection.ClearSelection(false);
            SetModelSelectionMod(false);
            operationHistoryWindow.window.visible = false;
            undoRedoManager.ClearHistory();
            terrain_brush.Cleanup();
            model_brush.ResetDocument();
            effectBrush.ResetDocument();
            ReleaseScenario();
            Sango.MapGen.MapGenContext.Current = null;
            SelectedCoord = default;
            bitmapFiles = null;
            lastSavedPath = "";
            pendingName = null;
            IsMapReady = false;
            autoSave.ResetTimer();
            ResetToolOptions();
            OpenDrawer(Drawer.None);
        }

        void DocumentLoaded()
        {
            if (pendingName != null) map.WorkContent = pendingName;
            map.showLimitLength = 3500;
            map.mapFog.fogEnabled = false;
            RenderSettings.fog = false;
            map.mapCamera.SetCamera(sceneCamera);
            studio?.DocumentChanged();
            document = null;
            IsMapReady = true;
            operationHistoryWindow.window.visible = PlayerPrefs.GetInt(HistoryKey + "Visible", 0) != 0;
            ResetCamera();
            terrain_brush.AutoImportLayerTexture();
            autoSave.ResetTimer();
        }

        public void CreateNewMap(int width, int height, string mapName)
        {
            PrepareMapChange();
            pendingName = mapName;
            try { map.NewMap(width, height); }
            finally { pendingName = null; }
            autoSave.MarkDirty();
        }

        public void LoadMapFromScenario(string path) => ImportScenario(path, true);
        public void LoadScenario(string path) => ImportScenario(path, false);

        void ImportScenario(string path, bool withMap)
        {
            try
            {
                var next = new Core.Scenario(path);
                // Editing already has the live grid, including any unsaved changes.
                // Avoid starting a game or loading a second CellSet
                // from Content/Map (an external pair may only exist beside its JSON).
                next.LoadForMapEditor();
                BindCityReferences(next);
                if (withMap)
                {
                    string key = next.Info.mapType;
                    if (string.IsNullOrEmpty(key)) throw new System.IO.InvalidDataException("剧本未指定地图");
                    string name = MapEditorStorage.Name(key);
                    string adjacent = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(
                        System.IO.Path.GetFullPath(path)), name + ".bin");
                    string file = MapEditorStorage.SamePath(path, System.IO.Path.ChangeExtension(adjacent, ".scenario.json"))
                        && System.IO.File.Exists(adjacent) ? adjacent : Path.FindFile($"Map/{name}.bin");
                    MapEditorStorage.ValidateMap(file);
                    PrepareMapChange();
                    map.LoadMap(file);
                    lastSavedPath = file;
                }
                if (!IsMapReady) throw new System.InvalidOperationException("请先打开地图");
                if (scenario != null)
                {
                    if (tool == Tool.City) SelectTool(Tool.Pan);
                    undoRedoManager.ClearHistory();
                    ReleaseScenario();
                }
                scenario = next;
                InvalidateCorrections();
                if (scenario.citySet != null)
                    foreach (Core.City city in scenario.citySet)
                        if (city != null) city.Render = new EditorBuildingRender(city);
                Sango.ScenarioMaker.ScenarioMaker.Instance.SetScenario(scenario);
                if (tool == Tool.City) city_brush.OnEnter();
                if (drawer == Drawer.Correction) ScanCorrections();
                autoSave.ShowSaveNotification("已载入剧本  " + System.IO.Path.GetFileName(path));
            }
            catch (System.Exception e)
            {
                autoSave.ShowSaveNotification("剧本加载失败  " + e.Message);
                Log.Error(e.ToString());
            }
        }

        void ReleaseScenario()
        {
            if (scenarioMakerWindow) EditorWindow.RemoveWindow(scenarioMakerWindow);
            scenarioMakerWindow = null;
            if (scenario == null) return;
            if (scenario.citySet != null)
                foreach (Core.City city in scenario.citySet)
                    if (city?.Render is EditorBuildingRender render) render.Clear();
            Sango.ScenarioMaker.ScenarioMaker.Instance.SetScenario(null);
            scenario = null;
        }

        void OpenScenarioMakerWindow()
        {
            if (scenario != null) Sango.ScenarioMaker.ScenarioMaker.Instance.SetScenario(scenario);
            if (!scenarioMakerWindow)
            {
                scenarioMakerWindow = (Sango.ScenarioMaker.ScenarioMakerWindow)
                    EditorWindow.AddWindow<Sango.ScenarioMaker.ScenarioMakerWindow>(
                        1001, new UnityEngine.Rect(0, 0, 800, 600), null, "剧本编辑器");
                scenarioMakerWindow.Initialize();
                scenarioMakerWindow.DocumentChanged = document =>
                {
                    if (document != scenario) return;
                    autoSave.MarkDirty();
                    InvalidateCorrections();
                    if (drawer == Drawer.Scenario) studio.Panel.Dirty = true;
                };
            }
            scenarioMakerWindow.visible = true;
        }

        public void CorrectCityPositions() => CorrectCityPositionsScale(1);
        public void CorrectCityPositionsScale(int scale)
        {
            if (scenario?.citySet == null) return;
            foreach (Core.City city in scenario.citySet)
            {
                var obj = city?.Render?.MapObject;
                if (obj == null) continue;
                var coord = map.PositionToCoords(obj.transform.position);
                city.x = coord.x * scale;
                city.y = coord.y * scale;
                city.rot = obj.transform.rotation.eulerAngles.y * Mathf.Deg2Rad;
            }
        }

        void ResetCamera()
        {
            SetCameraControlType(1);
            var center = new Vector3(mapData.world_height * .5f, 0, mapData.world_width * .5f);
            map.mapCamera.SetPoseRaw(center, Mathf.Clamp(Mathf.Min(center.x, center.z), 120, 950),
                new Vector3(68, MapCamera.NorthYaw, 0));
            map.mapCamera.ApplyViewDistance();
        }

        public void SetCameraControlType(int mode)
        {
            if (!IsMapReady) return;
            ViewIs311Camera = TouchMode || mode == 1;
            EditorCameraExtend.Instance.enabled = !ViewIs311Camera;
            map.mapSkyBox?.SetVisible(ViewIs311Camera);
            map.mapCamera.enabled = ViewIs311Camera;
            map.mapCamera.NeedUpdateCamera();
        }

        public void SetModelSelectionMod(bool enable)
        {
            // RTEditor's mouse emulation would otherwise select objects during a pinch.
            enable &= !TouchMode;
            SceneGizmoExtend.Instance.enabled = false;
            if (SceneGizmoExtend.Instance._gizmoCamera) SceneGizmoExtend.Instance._gizmoCamera.enabled = false;
            RuntimeEditorApplication.Instance.enabled = enable;
            EditorGizmoSystem.Instance.enabled = enable;
            selection.enabled = enable;
            transforms.enabled = enable;
            EditorMeshDatabase.Instance.enabled = enable;
            MessageListenerDatabase.Instance.enabled = enable;
            InputDevice.Instance.enabled = enable;
            if (enable) EditorGizmoSystem.Instance.EnsureInitialized();
        }

        public void ForceCameraToGameObject(GameObject obj)
        {
            if (!obj) return;
            if (!TouchMode)
            {
                selection.ClearSelection(false);
                selection.AddObjectToSelection(obj, false);
            }
            ForceCameraToPosition(obj.transform.position);
        }

        public void ForceCameraToPosition(Vector3 position) => map.mapCamera.position = position;
        public static float QueryHeight(Vector3 pos) => QueryHeight(pos, out float value) ? value : 0;
        public static bool QueryHeight(Vector3 pos, out float height)
        {
            pos.y = 500;
            bool found = Physics.Raycast(pos, Vector3.down, out var hit, 1000, MapLayers.TerrainHitMask,
                QueryTriggerInteraction.Ignore);
            height = hit.point.y;
            return found;
        }

        void RegisterUndoRedoAction(IUndoableAndRedoableAction action)
        {
            string name = action switch
            {
                PostObjectSelectionChangedAction _ => "选取模型",
                PostGizmoTransformedObjectsAction _ => "变换模型",
                ObjectDuplicationAction _ => "复制模型",
                DeleteSelectedObjectsAction _ => "删除模型",
                _ => null
            };
            if (name != null) undoRedoManager.AddCommand(new ModelEditCommand(this, action, name));
        }

        void OnDestroy()
        {
            if (Active != this) return;
            Active = null;
            if (map != null) map.OnMapLoaded -= DocumentLoaded;
            if (selection) selection.IsOverUIHandler -= IsPointerOverUI;
            if (transforms) transforms.overrideAction = null;
            FinishStroke();
            if (IsMapReady) CheckBrush()?.Clear();
            undoRedoManager?.ClearHistory();
            terrain_brush?.Cleanup();
            grid_brush?.Dispose();
            ReleaseScenario();
            Sango.MapGen.MapGenContext.Current = null;
            if (IsMapReady) map.Clear();
            if (operationHistoryWindow != null) EditorWindow.RemoveWindow(operationHistoryWindow.window);
            studio?.Dispose();
            theme?.Dispose();
            if (runtime) Destroy(runtime);
            if (originalCamera) originalCamera.gameObject.SetActive(true);
            if (lightObject) lightObject.SetActive(true);
            if (post) post.SetActive(true);
            Core.GameController.Instance.DragMoveViewEnabled = previousDrag;
            RenderSettings.fog = previousFog;
            UnityEngine.Application.targetFrameRate = previousFps;
            Shader.DisableKeyword("SANGO_EDITOR");
            Shader.SetGlobalFloat("_BrushType", 0);
            Shader.SetGlobalFloat("_TerrainTypeShowFlag", 0);
            IsEditOn = false;
        }
    }
}
