using UnityEngine;
using UnityEngine.EventSystems;
using Step = Sango.Tools.MapEditorGesture.Action;

namespace Sango.Tools
{
    public partial class MapEditor
    {
        readonly MapEditorGesture gesture = new MapEditorGesture();
        internal Vector2 PointerPosition { get; private set; }
        internal bool PointerPressed { get; private set; }
        internal bool SamplingArmed => sample || singleSample;
        internal bool SampleHeld => SamplingArmed || Input.GetKey(KeyCode.LeftAlt);
        internal bool AlternateHeld => alternate || Input.GetKey(KeyCode.LeftShift);
        internal bool IsPainting => gesture.Active || stroke != null;
        internal Step PointerAction { get; private set; }
        internal bool Dragged => gesture.Dragged;
        BrushBase stroke;
        Vector3 terrainPoint;
        bool hasHit, sample, singleSample, alternate;
        Vector2 previousMouse;
        bool mouseValid;
        public ShortcutConfig shortcuts = new ShortcutConfig();

        public sealed class ShortcutConfig
        {
            public KeyCode save, undo, redo, load, toggleView;
            public ShortcutConfig() => ResetToDefault();
            public void ResetToDefault()
            {
                save = KeyCode.S;
                undo = KeyCode.Z;
                redo = KeyCode.Y;
                load = KeyCode.L;
                toggleView = KeyCode.V;
            }
        }

        void ResetToolOptions()
        {
            sample = singleSample = alternate = mouseValid = false;
            studio?.Panel.Reset();
        }

        internal void DrawSampleToggle()
        {
            bool enabled = SamplingArmed;
            if (form.Toggle(enabled, singleSample ? "取消取色" : "取样") == enabled) return;
            sample = !enabled;
            singleSample = false;
            HideBrushPreview();
            mouseValid = false;
        }

        void HideBrushPreview()
        {
            if (tool == Tool.Terrain) terrain_brush?.HidePointer();
            if (tool == Tool.Grid) grid_brush?.ClearBrushShow();
        }

        internal void ArmSingleSample()
        {
            FinishStroke();
            singleSample = true;
            sample = mouseValid = false;
            if (TouchMode) OpenDrawer(Drawer.None);
        }

        internal void EndSingleSample()
        {
            singleSample = false;
            mouseValid = false;
        }

        bool Blocked(Vector2 point, int finger)
        {
            // 系统键盘的收起动画可能晚于属性抽屉，期间的触点不能成为画布上的一次取样。
            if (TouchMode && SamplingArmed && TouchScreenKeyboard.visible) return true;
            var system = EventSystem.current;
            if (system && system.IsPointerOverGameObject(finger)) return true;
            if (windows.IsModalOpen || EditorWindow.IsPointOverUI(point)) return true;
            return WorkspaceCovers(point);
        }

        public bool IsPointerOverUI() => EditingText || (TouchMode && Input.touchCount > 0
            ? Blocked(Input.GetTouch(0).position, Input.GetTouch(0).fingerId)
            : Blocked(Input.mousePosition, -1));

        internal bool TryGetTerrainPoint(out Vector3 point)
        {
            point = terrainPoint;
            return hasHit;
        }

        internal void FinishStroke()
        {
            var active = stroke;
            stroke = null;
            active?.FinishStroke();
            if (gesture.Active) gesture.Block();
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused) InterruptInput();
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) InterruptInput();
        }

        void InterruptInput()
        {
            FinishStroke();
            gesture.Block();
            EndSingleSample();
            terrain_brush?.CancelScreenSample();
            if (tool == Tool.Terrain) terrain_brush?.SetSpacePreview(false);
            HideBrushPreview();
        }

        void Update()
        {
            if (Active != this) return;
            autoSave.Update();
            if (EditingText) { FinishStroke(); HideBrushPreview(); return; }
            if (tool == Tool.Terrain && !TouchMode)
                terrain_brush.SetSpacePreview(!windows.IsModalOpen && !Confirming &&
                    GUIUtility.keyboardControl == 0 && Input.GetKey(KeyCode.Space));
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (singleSample) { FinishStroke(); EndSingleSample(); return; }
                FinishStroke();
                if (windows.IsModalOpen) windows.CloseAll();
                else if (operationHistoryWindow.window.visible) operationHistoryWindow.window.visible = false;
                else if (drawer != Drawer.None) OpenDrawer(Drawer.None);
                else if (tool != Tool.Pan) CancelTool();
                else OpenDrawer(Drawer.File);
                return;
            }
            if (windows.IsModalOpen || Confirming || !IsMapReady)
            {
                FinishStroke();
                if (!windows.IsModalOpen && !Confirming) HandleShortcuts();
                return;
            }
            if (HandleShortcuts()) return;
            ProcessPointer();
            if (tool == Tool.Grid) grid_brush.UpdateText(map.ViewRectCache);
        }

        bool HandleShortcuts()
        {
            if (TouchMode || GUIUtility.keyboardControl != 0 && !Input.GetKey(KeyCode.LeftControl)) return false;
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
            if (ctrl && (Input.GetKeyDown(shortcuts.load) || Input.GetKeyDown(KeyCode.O)))
            {
                FinishStroke();
                OpenMapDialog();
                return true;
            }
            if (!IsMapReady) return false;
            if (ctrl && Input.GetKeyDown(shortcuts.undo)) Undo();
            else if (ctrl && Input.GetKeyDown(shortcuts.redo)) Redo();
            else if (ctrl && Input.GetKeyDown(shortcuts.save)) Save();
            else if (Input.GetKeyDown(shortcuts.toggleView)) SetCameraControlType(ViewIs311Camera ? 0 : 1);
            else return false;
            return true;
        }

        void ProcessPointer()
        {
            PointerPressed = hasHit = false;
            int count = TouchMode ? Input.touchCount : 0;
            Touch a = count > 0 ? Input.GetTouch(0) : default;
            Touch b = count > 1 ? Input.GetTouch(1) : default;
            if (!TouchMode)
            {
                bool up = Input.GetMouseButtonUp(0);
                bool down = Input.GetMouseButtonDown(0);
                a = new Touch { position = Input.mousePosition, fingerId = -1,
                    phase = up ? TouchPhase.Ended : down ? TouchPhase.Began : TouchPhase.Moved };
                if (up || down || Input.GetMouseButton(0)) count = 1;
            }
            bool blocked = count > 0 && (Blocked(a.position, a.fingerId) ||
                (count > 1 && Blocked(b.position, b.fingerId)));
            PointerAction = gesture.Step(count, a, b, blocked, tool == Tool.Pan && TouchMode,
                TouchMode ? 6 * GuiScale : 5);
            if (PointerAction == Step.Interrupt)
            {
                FinishStroke();
                EndSingleSample();
                HideBrushPreview();
                return;
            }
            if (PointerAction == Step.Navigate)
            {
                Navigate(gesture.Position, gesture.Delta, gesture.Scale);
                return;
            }
            if (PointerAction == Step.None)
            {
                if (TouchMode) return;
                if (blocked || count == 0 && Blocked(a.position, -1))
                {
                    if (mouseValid) HideBrushPreview();
                    mouseValid = false;
                    return;
                }
                if (count != 0) return;
                if (mouseValid && previousMouse == a.position && !Input.anyKey && !Input.GetKeyUp(KeyCode.Space)
                    && !Input.GetKeyUp(KeyCode.LeftAlt) && !Input.GetMouseButtonUp(1)
                    && Input.mouseScrollDelta == Vector2.zero && sceneCamera.transform.position == lastCameraPosition
                    && sceneCamera.transform.rotation == lastCameraRotation) return;
                previousMouse = a.position;
                lastCameraPosition = sceneCamera.transform.position;
                lastCameraRotation = sceneCamera.transform.rotation;
                mouseValid = true;
            }
            PointerPosition = a.position;
            var brush = CheckBrush();
            PointerPressed = TouchMode ? PointerAction == Step.Release : PointerAction == Step.Begin;
            Ray ray = sceneCamera.ScreenPointToRay(PointerPosition);
            // Pick from full-resolution vertices before, during and after a stroke.
            // The physics mesh is coarser and its updates are batched while sculpting.
            if (tool == Tool.Terrain && map.mapTerrain != null)
                hasHit = map.mapTerrain.TryGetMapHit(ray, out terrainPoint);
            else if (Physics.Raycast(ray, out var hit, map.showLimitLength + 2000, rayCastLayer,
                QueryTriggerInteraction.Ignore))
            {
                hasHit = true;
                terrainPoint = hit.point;
            }
            else if (map.mapTerrain != null) hasHit = map.mapTerrain.TryGetMapHit(ray, out terrainPoint);
            if (hasHit)
            {
                var hex = map.mapGrid.hexWorld.PositionToHex(terrainPoint);
                SelectedCoord = Sango.Hexagon.Coord.OffsetFromCube(hex);
            }
            else if (tool == Tool.Terrain || tool == Tool.Grid || tool == Tool.Sky)
            {
                FinishStroke();
                HideBrushPreview();
                // 桌面悬停可经过图外空白，不应令下一次取色意外变成绘制。
                if (PointerAction != Step.None) EndSingleSample();
                return;
            }
            if (brush == null) return;
            if (PointerAction == Step.Begin) stroke = brush;
            brush.Update();
            if (PointerAction == Step.Release)
            {
                FinishStroke();
                if (TouchMode) HideBrushPreview();
            }
        }

        Vector3 lastCameraPosition;
        Quaternion lastCameraRotation;

        // Pan and zoom around the same point on the horizontal editing plane.
        void Navigate(Vector2 point, Vector2 delta, float scale)
        {
            if (delta == Vector2.zero && Mathf.Approximately(scale, 1)) return;
            var cam = map.mapCamera;
            var plane = new Plane(Vector3.up, cam.position);
            var oldRay = sceneCamera.ScreenPointToRay(point - delta);
            var nextRay = sceneCamera.ScreenPointToRay(point);
            float distance = Mathf.Clamp(cam.distance / scale, 25, 3000);
            Vector3 center = cam.position;
            if (plane.Raycast(oldRay, out float before) && plane.Raycast(nextRay, out float after))
            {
                Vector3 anchor = oldRay.GetPoint(before);
                center = anchor - (nextRay.GetPoint(after) - center) * (distance / Mathf.Max(.1f, cam.distance));
                center.x = Mathf.Clamp(center.x, 0, mapData.world_height);
                center.z = Mathf.Clamp(center.z, 0, mapData.world_width);
            }
            cam.SetPoseRaw(center, distance, cam.lookRotate);
        }

        void CancelTool()
        {
            FinishStroke();
            selection.ClearSelection(false);
            CheckBrush()?.Clear();
            SetModelSelectionMod(tool == Tool.Model);
            ResetToolOptions();
            CheckBrush()?.OnEnter();
        }

        void Undo() { FinishStroke(); mapLabel_brush.CancelSelection(); undoRedoManager.Undo(); }
        void Redo() { FinishStroke(); mapLabel_brush.CancelSelection(); undoRedoManager.Redo(); }
        void Save() { FinishStroke(); autoSave.QuickSave(); }
    }
}
