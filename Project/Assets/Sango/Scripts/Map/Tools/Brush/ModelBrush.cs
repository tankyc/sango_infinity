using Sango.Core;
using Sango.Render;
using Sango.Tools.UndoRedo;
using System.Collections.Generic;
using UnityEngine;

namespace Sango.Tools
{
    public sealed class ModelBrush : BrushBase
    {
        const int PageSize = 8;
        static readonly string[] Types = { "全部", "城池", "关卡", "港口", "内政", "军事", "植被", "其他" };
        readonly List<ModelConfig> library = new List<ModelConfig>();
        readonly List<MapObject> objects = new List<MapObject>();
        readonly string[] captions = new string[PageSize];
        static readonly int PickLayers = LayerMask.GetMask("Default", "Tree", "Building", "BuildingNoOutLine");
        readonly RaycastHit[] hits = new RaycastHit[24];
        RTEditor.EditorObjectSelection selection;
        int savedLayers, savedCopyLayers, blockFrame = -1, objectCount, applied;
        int type = 1, page, nextId = -1;
        bool locate, confirmDelete;
        string caption;
        internal MapObject SelectedObject => target;
        internal string Hint => preview ? "点选地图放置模型" : moving ? "点选移动目标" : copying ? "点选复制目标"
            : target ? caption : MapEditor.TouchMode ? "点选模型 · 打开模型面板调整" : "点选模型 · W 移动 / E 旋转 / R 缩放";
        bool placed, snap, random, moving, copying, refresh;
        string filter = "", binding;
        GameObject preview;
        ModelConfig config;
        MapObject target;
        float yaw;

        public ModelBrush(MapEditor editor) : base(editor) { }

        public override void OnEnter()
        {
            editor.undoRedoManager.HistoryChanged += Invalidate;
            if (!MapEditor.TouchMode)
            {
                selection = RTEditor.EditorObjectSelection.Instance;
                selection.SelectionChanged += OnSelectionChanged;
                selection.ObjectFilter = CanSelect;
                selection.BlockInput = BlockEditorInput;
                selection.PickOverride = PickDesktop;
                selection.DuplicateOverride = DuplicateSelection;
                var settings = selection.ObjectSelectionSettings;
                savedLayers = settings.SelectableLayers;
                savedCopyLayers = settings.DuplicatableLayers;
                settings.SelectableLayers |= PickLayers;
                settings.DuplicatableLayers |= PickLayers;
            }
            Rebuild();
        }

        public override void Clear()
        {
            editor.undoRedoManager.HistoryChanged -= Invalidate;
            if (selection)
            {
                selection.SelectionChanged -= OnSelectionChanged;
                selection.ObjectFilter = null;
                selection.BlockInput = null;
                selection.PickOverride = null;
                selection.DuplicateOverride = null;
                selection.ObjectSelectionSettings.SelectableLayers = savedLayers;
                selection.ObjectSelectionSettings.DuplicatableLayers = savedCopyLayers;
            }
            selection = null;
            ClearPreview();
            SetTarget(null);
            objects.Clear();
        }

        bool BlockEditorInput() => preview || moving || copying || blockFrame == Time.frameCount || editor.ModelInputBlocked;

        bool CanSelect(GameObject obj) => obj && obj.TryGetComponent<MapObject>(out var item) &&
            item.isAdded && item.canSave && item.manager == editor.map;

        void OnSelectionChanged(RTEditor.ObjectSelectionChangedEventArgs args)
        {
            var obj = selection.LastSelectedGameObject;
            SetTarget(selection.NumberOfSelectedObjects == 1 && CanSelect(obj) ? obj.GetComponent<MapObject>() : null);
        }

        void SetTarget(MapObject item)
        {
            target = item;
            moving = copying = confirmDelete = false;
            if (!item) return;
            ClearPreview();
            binding = item.bindId.ToString();
            caption = $"物件 {item.objId}    模型 {item.modelId}";
            if (!placed || type != 0 && type != item.objType)
            {
                placed = true;
                if (type != 0) type = item.objType >= 0 && item.objType < Types.Length ? item.objType : 0;
                refresh = true;
            }
            locate = true;
        }

        void ClearTarget()
        {
            if (selection) selection.ClearSelection(false);
            SetTarget(null);
        }

        internal void ResetDocument()
        {
            nextId = -1;
            objects.Clear();
            config = null;
            target = null;
        }

        void Invalidate()
        {
            // History jumps can replace a model without changing the total count.
            int cursor = editor.undoRedoManager.AppliedCount;
            if (placed && (objectCount != editor.map.mapModels.dynamicObjects.Count || Mathf.Abs(applied - cursor) > 1))
                refresh = true;
            applied = cursor;
            if (target && target.isAdded) binding = target.bindId.ToString();
            else SetTarget(null);
            if (selection && selection.NumberOfSelectedObjects > 0)
                RTEditor.EditorGizmoSystem.Instance.RefreshSelectionPose();
        }

        void Rebuild()
        {
            refresh = false;
            applied = editor.undoRedoManager.AppliedCount;
            library.Clear();
            objects.Clear();
            if (placed)
            {
                objectCount = editor.map.mapModels.dynamicObjects.Count;
                foreach (var obj in editor.map.mapModels.dynamicObjects)
                    if (obj is MapObject item && item && item.canSave && (type == 0 || type == item.objType))
                        objects.Add(item);
            }
            else
            {
                GameData.Instance.ModelConfigs.ForEach(item =>
                {
                    if ((type == 0 || type == item.modelType) && (filter.Length == 0 ||
                        (item.Name?.IndexOf(filter, System.StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                        item.Id.ToString().Contains(filter))) library.Add(item);
                });
            }
            if (!target || !target.isAdded) { target = null; moving = copying = false; }
            ShowPage(page);
        }

        int Count => placed ? objects.Count : library.Count;
        int PageCount => Mathf.Max(1, (Count + PageSize - 1) / PageSize);

        void ShowPage(int index)
        {
            page = Mathf.Clamp(index, 0, PageCount - 1);
            for (int row = 0; row < PageSize; ++row)
            {
                int i = page * PageSize + row;
                if (i >= Count) { captions[row] = null; continue; }
                captions[row] = placed ? $"物件 {objects[i].objId}    模型 {objects[i].modelId}" :
                    $"{library[i].Id}    {library[i].Name}";
            }
        }

        public override void OnGUI()
        {
            if (refresh) Rebuild();
            if (locate && target && placed) ShowPage(objects.IndexOf(target) / PageSize);
            locate = false;
            MapEditor.DrawSection("模型类别");
            int category = GUILayout.SelectionGrid(type, Types, 4, GUILayout.Height(78));
            if (category != type) { type = category; page = 0; ClearTarget(); ClearPreview(); Rebuild(); }
            GUILayout.BeginHorizontal();
            snap = GUILayout.Toggle(snap, "吸附格心");
            if (!placed) random = GUILayout.Toggle(random, "随机朝向");
            if (GUILayout.Button(placed ? "模型库" : "已放置"))
            {
                placed = !placed;
                page = 0;
                ClearTarget();
                ClearPreview();
                Rebuild();
            }
            GUILayout.EndHorizontal();
            if (!placed)
            {
                if (preview && GUILayout.Button("取消放置  " + config.Name)) ClearPreview();
                MapEditor.DrawSection("搜索名称或编号");
                string input = GUILayout.TextField(filter);
                if (input != filter) { filter = input; page = 0; Rebuild(); }
                if (preview && !random)
                {
                    yaw = GUILayout.HorizontalSlider(yaw, 0, 360);
                    preview.transform.localRotation = Quaternion.Euler(0, yaw, 0);
                }
            }
            else if (target && target.isAdded)
            {
                MapEditor.DrawSection(caption);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(moving ? "取消移动" : "移动到…")) { moving = !moving; copying = confirmDelete = false; }
                if (GUILayout.Button(copying ? "取消复制" : "复制到…")) { copying = !copying; moving = confirmDelete = false; }
                if (GUILayout.Button("定位")) editor.ForceCameraToPosition(target.position);
                GUILayout.EndHorizontal();
                if (moving || copying) GUILayout.Label("在地图上点选目标位置");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("左转 30°")) Edit(target.position, target.rotation - Vector3.up * 30, target.bindId);
                if (GUILayout.Button("右转 30°")) Edit(target.position, target.rotation + Vector3.up * 30, target.bindId);
                if (GUILayout.Button(confirmDelete ? "取消删除" : "删除")) confirmDelete = !confirmDelete;
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("缩小")) Resize(1 / 1.1f);
                if (GUILayout.Button("重置比例")) Edit(target.position, target.rotation, target.bindId, Vector3.one);
                if (GUILayout.Button("放大")) Resize(1.1f);
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                GUILayout.Label("绑定编号");
                binding = GUILayout.TextField(binding, 10, GUILayout.Width(104));
                if (GUILayout.Button("应用") && int.TryParse(binding, out var id) && id != target.bindId)
                    Edit(target.position, target.rotation, id);
                GUILayout.EndHorizontal();
                if (confirmDelete && GUILayout.Button($"确认删除物件 {target.objId}"))
                {
                    var item = target;
                    ClearTarget();
                    editor.undoRedoManager.AddCommand(new Remove(item), true);
                }
            }
            else if (selection && selection.NumberOfSelectedObjects > 1)
                GUILayout.Label($"已选择 {selection.NumberOfSelectedObjects} 个物件");
            else GUILayout.Label("点选地图上的模型，或从下方列表定位。");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("上一页")) ShowPage(page - 1);
            GUILayout.Label($"{page + 1} / {PageCount}");
            if (GUILayout.Button("下一页")) ShowPage(page + 1);
            GUILayout.EndHorizontal();
            if (Count == 0) GUILayout.Label("没有匹配的模型");
            for (int row = 0; row < PageSize && captions[row] != null; ++row)
            {
                int i = page * PageSize + row;
                var background = GUI.backgroundColor;
                if (placed ? objects[i] == target : preview && config == library[i])
                    GUI.backgroundColor = new Color(1f, .78f, .38f);
                bool clicked = GUILayout.Button(captions[row]);
                GUI.backgroundColor = background;
                if (!clicked) continue;
                if (!placed) SelectModel(library[i]);
                else SelectObject(objects[i]);
            }
        }

        void SelectObject(MapObject item)
        {
            if (!item || !item.isAdded) return;
            editor.ForceCameraToGameObject(item.gameObject);
            SetTarget(item);
        }

        void SelectModel(ModelConfig item)
        {
            ClearPreview();
            ClearTarget();
            config = item;
            preview = PoolManager.Create(item.model);
            if (!preview) { editor.autoSave.ShowSaveNotification("无法载入模型  " + item.Name); return; }
            // A reused preview may still have its previous owner's position.
            preview.SetActive(false);
            preview.transform.SetParent(null, false);
            preview.transform.localRotation = Quaternion.Euler(0, yaw, 0);
        }

        void ClearPreview()
        {
            if (preview) PoolManager.Recycle(preview);
            preview = null;
        }

        public override void Update()
        {
            if (!MapEditor.TouchMode && Input.GetMouseButtonDown(1))
            {
                ClearPreview();
                moving = copying = confirmDelete = false;
                return;
            }
            if (!placed && !preview && config != null && Input.GetKeyDown(KeyCode.Space) &&
                !editor.ModelInputBlocked) SelectModel(config);
            if (!preview && !moving && !copying)
            {
                if (MapEditor.TouchMode && editor.PointerPressed) SetTarget(Pick(editor.PointerPosition, 19));
                return;
            }
            if (editor.PointerPressed) blockFrame = Time.frameCount;
            if (!editor.TryGetTerrainPoint(out var point)) return;
            if (snap)
            {
                var coords = editor.map.PositionToCoords(point);
                point = editor.map.CoordsToPosition(coords.x, coords.y);
            }
            if (preview)
            {
                preview.transform.position = point;
                if (!preview.activeSelf) preview.SetActive(true);
            }
            if (!editor.PointerPressed) return;
            if (copying && target && target.isAdded)
            {
                Duplicate(target, point);
                copying = editor.AlternateHeld;
            }
            else if (moving && target && target.isAdded)
            {
                Edit(point, target.rotation, target.bindId);
                moving = copying = false;
            }
            else if (preview) Modify(point, editor);
        }

        GameObject PickDesktop()
        {
            var item = Pick(Input.mousePosition, 5);
            return item ? item.gameObject : null;
        }

        MapObject Pick(Vector2 screen, float tolerance)
        {
            var camera = editor.SceneCamera;
            if (!camera) return null;
            var ray = camera.ScreenPointToRay(screen);
            float limit = editor.map.showLimitLength + 2000;
            if (Physics.Raycast(ray, out var terrain, limit, MapLayers.TerrainHitMask, QueryTriggerInteraction.Ignore))
                limit = terrain.distance + 2;
            return PickObject(camera, screen, limit, tolerance * MapEditor.GuiScale,
                editor.map, editor.map.mapModels.dynamicObjects, hits);
        }

        // MapObject anchors live on several layers. A pooled model may have a child
        // collider, or none while loading. Resolve the nearest live anchor first.
        internal static MapObject PickObject(Camera camera, Vector2 screen, float limit, float radius,
            MapRender map, List<IMapManageObject> items, RaycastHit[] hits)
        {
            Ray ray = camera.ScreenPointToRay(screen);
            int count = Physics.RaycastNonAlloc(ray, hits, limit, PickLayers, QueryTriggerInteraction.Ignore);
            MapObject nearest = null;
            float distance = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                if (hits[i].distance >= distance) continue;
                var item = hits[i].collider.GetComponentInParent<MapObject>();
                if (!item || !item.isAdded || !item.visible || !item.editorShow || item.manager != map) continue;
                nearest = item;
                distance = hits[i].distance;
            }
            // Do not pick through the editor-only city built from the scenario.
            if (nearest) return nearest.canSave ? nearest : null;

            // A finger may land a few pixels off a small tree. Only project visible
            // anchors on a missed tap, never on hover, drag or a successful ray hit.
            float best = radius * radius;
            for (int i = 0; i < items.Count; ++i)
            {
                if (!(items[i] is MapObject item) || !item.isAdded || !item.visible || !item.editorShow ||
                    !item.canSave || item.manager != map || !item || !item.gameObject.activeInHierarchy) continue;
                Vector3 world = item.position;
                if (Vector3.Dot(world - ray.origin, ray.direction) > limit) continue;
                var pos = camera.WorldToScreenPoint(world);
                if (pos.z < camera.nearClipPlane || pos.z > camera.farClipPlane) continue;
                float pixels = ((Vector2)pos - screen).sqrMagnitude;
                if (pixels > best || pixels == best && pos.z >= distance) continue;
                nearest = item;
                best = pixels;
                distance = pos.z;
            }
            return nearest;
        }

        internal void DrawSelectionHud()
        {
            if (!target || !target.isAdded || !target.visible || !editor.SceneCamera) return;
            var point = editor.SceneCamera.WorldToScreenPoint(target.position);
            if (point.z <= 0) return;
            var screen = new Vector2(point.x, Screen.height - point.y) / MapEditor.GuiScale;
            if (!MapEditor.GuiBounds.Contains(screen)) return;
            var color = GUI.color;
            GUI.color = new Color(1, .8f, .35f);
            const int side = 19;
            for (int i = -1; i <= 1; i += 2)
                for (int j = -1; j <= 1; j += 2)
                {
                    float x = screen.x + i * side, y = screen.y + j * side;
                    GUI.DrawTexture(new UnityEngine.Rect(x - (i > 0 ? 9 : 0), y - (j > 0 ? 2 : 0), 9, 2), Texture2D.whiteTexture);
                    GUI.DrawTexture(new UnityEngine.Rect(x - (i > 0 ? 2 : 0), y - (j > 0 ? 9 : 0), 2, 9), Texture2D.whiteTexture);
                }
            GUI.color = color;
            if (MapEditor.TouchMode)
                GUI.Box(new UnityEngine.Rect(screen.x - 90, screen.y - 58, 180, 32), caption);
        }

        int NextObjectId()
        {
            if (nextId < 0)
            {
                nextId = 1;
                foreach (var obj in editor.map.mapModels.dynamicObjects)
                    nextId = Mathf.Max(nextId, obj.objId + 1);
            }
            return nextId++;
        }

        RTEditor.IUndoableAndRedoableAction DuplicateSelection(List<GameObject> sources, List<GameObject> copies)
        {
            var group = new ModelEditCommand.Copies();
            foreach (var obj in sources)
            {
                if (!CanSelect(obj)) continue;
                var source = obj.GetComponent<MapObject>();
                var item = MakeCopy(source, source.position);
                group.Add(item);
                copies.Add(item.gameObject);
            }
            return copies.Count == 0 ? null : group;
        }

        MapObject MakeCopy(MapObject source, Vector3 point)
        {
            var item = MapObject.Create(source.modelId);
            item.objId = NextObjectId();
            item.objType = source.objType;
            item.modelId = source.modelId;
            item.modelAsset = source.modelAsset;
            item.position = point;
            item.rotation = source.rotation;
            item.scale = source.scale;
            item.coords = editor.map.PositionToCoords(point);
            item.bounds = source.bounds;
            // A copy must not take over a city binding.
            item.bindId = 0;
            return item;
        }

        internal MapObject Duplicate(MapObject source, Vector3 point)
        {
            var item = MakeCopy(source, point);
            editor.undoRedoManager.AddCommand(new ModelEditCommand(editor,
                new ModelEditCommand.ObjectCreateAction(item), "复制模型"), true);
            return item;
        }

        public override void Modify(Vector3 center, MapEditor editor)
        {
            if (!preview) return;
            var item = MapObject.Create(config.Id);
            item.objId = NextObjectId();
            item.objType = config.modelType;
            item.modelId = config.Id;
            item.modelAsset = config.model;
            item.position = center;
            item.rotation = Vector3.up * (random ? Random.Range(0, 360f) : yaw);
            item.scale = preview.transform.localScale;
            item.coords = editor.map.PositionToCoords(center);
            item.bounds = config.bounds;
            editor.undoRedoManager.AddCommand(new ModelEditCommand(editor,
                new ModelEditCommand.ObjectCreateAction(item), "放置模型"), true);
            if (!editor.AlternateHeld) ClearPreview();
        }

        void Resize(float factor)
        {
            Vector3 next = target.scale * factor;
            if (next.sqrMagnitude < .0001f || next.sqrMagnitude > 30000) return;
            Edit(target.position, target.rotation, target.bindId, next);
        }

        void Edit(Vector3 position, Vector3 rotation, int bindId, Vector3? scale = null) =>
            editor.undoRedoManager.AddCommand(new TransformEdit(target, position, rotation,
                editor.map.PositionToCoords(position), bindId, scale ?? target.scale), true);

        internal sealed class TransformEdit : IUndoableCommand
        {
            readonly MapObject item;
            Vector3 position, rotation, scale;
            Vector2Int coords;
            int bind;
            public TransformEdit(MapObject item, Vector3 position, Vector3 rotation, Vector2Int coords, int bind, Vector3 scale)
            {
                this.item = item;
                this.position = position;
                this.rotation = rotation;
                this.coords = coords;
                this.bind = bind;
                this.scale = scale;
            }
            public string Description => "调整模型";
            public void Execute()
            {
                (item.position, position) = (position, item.position);
                (item.rotation, rotation) = (rotation, item.rotation);
                (item.scale, scale) = (scale, item.scale);
                (item.coords, coords) = (coords, item.coords);
                (item.bindId, bind) = (bind, item.bindId);
            }
            public void Undo() => Execute();
            public void Redo() => Execute();
            public void Destroy() { }
        }

        internal sealed class Remove : IUndoableCommand
        {
            readonly ModelEditCommand.ObjectCreateAction action;
            bool detached;
            public Remove(MapObject item) => action = new ModelEditCommand.ObjectCreateAction(item);
            public string Description => "删除模型";
            public void Execute() { action.Undo(); detached = true; }
            public void Redo() => Execute();
            public void Undo() { action.Redo(); detached = false; }
            public void Destroy() { if (detached) action.OnRemovedFromUndoRedoStack(); }
        }
    }
}
