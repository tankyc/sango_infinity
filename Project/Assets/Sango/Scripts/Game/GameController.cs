﻿/*
 * 文件名：GameController.cs
 * 描述：游戏控制器类，处理游戏中的输入事件和相机控制
 * 创建日期：2026-03-27
 * 最后修改：2026-03-27
 */

using Sango.Render;
using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Sango.Core
{
    /// <summary>
    /// 游戏控制器类，处理游戏中的输入事件和相机控制
    /// </summary>
    public class GameController : Singleton<GameController>
    {
        /// <summary>
        /// 是否启用控制器
        /// </summary>
        public bool Enabled { get; set; }

        /// <summary>
        /// 是否启用键盘移动
        /// </summary>
        public bool KeyboardMoveEnabled { get; set; }

        /// <summary>
        /// 是否启用视角旋转
        /// </summary>
        public bool RotateViewEnabled { get; set; }

        /// <summary>
        /// 是否启用拖动移动视角
        /// </summary>
        public bool DragMoveViewEnabled { get; set; }

        /// <summary>
        /// 是否启用缩放视角
        /// </summary>
        public bool ZoomViewEnabled { get; set; }

        /// <summary>
        /// 是否启用边界移动视角
        /// </summary>
        public bool BorderMoveViewEnabled { get; set; }

        /// <summary>
        /// 控制类型枚举
        /// </summary>
        enum ControlType : byte
        {
            /// <summary>
            /// 无控制
            /// </summary>
            None = 0,
            /// <summary>
            /// 移动控制
            /// </summary>
            Move,
            /// <summary>
            /// 旋转控制
            /// </summary>
            Rotate,
        }

        /// <summary>
        /// 当前控制类型
        /// </summary>
        ControlType controlType = ControlType.None;

        //public delegate void OnClickCell(Cell cell);
        //public delegate void OnDoubleClickCell(Cell cell);

        /// <summary>
        /// 单元格进入事件委托
        /// </summary>
        public delegate void OnCellOverEnter(Cell cell);

        /// <summary>
        /// 单元格退出事件委托
        /// </summary>
        public delegate void OnCellOverExit(Cell cell);

        /// <summary>
        /// 单元格停留事件委托
        /// </summary>
        public delegate void OnCellOverStay(Cell cell, Vector3 hitPoint, bool isOverUI);

        /// <summary>
        /// 取消处理事件委托
        /// </summary>
        public delegate void OnCancelHandle();

        /// <summary>
        /// 点击处理事件委托
        /// </summary>
        public delegate void OnClickHandle(Cell cell);

        //public delegate void OnKeyDown(KeyCode keyCode);

        //public OnClickCell onClickCell;
        //public OnDoubleClickCell onDoubleClickCell;

        /// <summary>
        /// 单元格进入事件
        /// </summary>
        public OnCellOverEnter onCellOverEnter;

        /// <summary>
        /// 单元格退出事件
        /// </summary>
        public OnCellOverExit onCellOverExit;

        /// <summary>
        /// 单元格停留事件
        /// </summary>
        public OnCellOverStay onCellOverStay;

        /// <summary>
        /// 取消处理事件
        /// </summary>
        public OnCancelHandle onCancelHandle;

        /// <summary>
        /// 点击处理事件
        /// </summary>
        public OnClickHandle onClickHandle;

        /// <summary>
        /// 右键点击处理事件
        /// </summary>
        public OnClickHandle onRClickHandle;

        /// <summary>
        /// 视角平面
        /// </summary>
        private Plane viewPlane = new Plane(Vector3.up, Vector3.zero);

        /// <summary>
        /// 构造函数
        /// </summary>
        public GameController()
        {
            KeyboardMoveEnabled = true;
            RotateViewEnabled = true;
            DragMoveViewEnabled = true;
            ZoomViewEnabled = true;
            BorderMoveViewEnabled = true;
        }

        /// <summary>
        /// 重置控制器设置
        /// </summary>
        public void Reset()
        {
            KeyboardMoveEnabled = true;
            RotateViewEnabled = true;
            DragMoveViewEnabled = true;
            ZoomViewEnabled = true;
            BorderMoveViewEnabled = true;
        }

        /// <summary>
        /// 复位输入残留状态（读档收尾、安卓切后台 / 失焦恢复时调用）。
        ///
        /// 安卓上触摸可能以 Canceled 收尾（切后台、手势返回、下拉通知栏），
        /// 此时若状态没清干净，之后的手指会被当成上一次手势的延续：地图拖不动、点屏幕没反应。
        /// 这里统一收尾，并让 UGUI 的输入模块重新起步（清掉"模拟鼠标仍按着"的卡死状态）。
        /// </summary>
        public void ResetInputState()
        {
            controlType = ControlType.None;
            isDragMoving = false;
            isRotateMoving = false;
            clickDownPushed = false;
            twoFinger = blockedTouch = strategyPress = false;
            twoFingerTap = default;
            Input.ResetInputAxes();

            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(null);

                BaseInputModule inputModule = EventSystem.current.currentInputModule;
                if (inputModule != null)
                {
                    // 停一拍再启动：让 UGUI 丢掉"上一次按压还没结束"的内部状态
                    inputModule.enabled = false;
                    inputModule.enabled = true;
                }
            }
        }

        /// <summary>
        /// 检查是否在UI上
        /// </summary>
        /// <returns>是否在UI上</returns>
        public bool IsOverUI()
        {
            return (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())/* || FairyGUI.Stage.isTouchOnUI*/;
        }

        /// <summary>
        /// 检查是否在UI上
        /// </summary>
        /// <param name="fingerId">触摸ID</param>
        /// <returns>是否在UI上</returns>
        public bool IsOverUI(int fingerId)
        {
            return (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(fingerId))/* || FairyGUI.Stage.isTouchOnUI*/;
        }

        /// <summary>
        /// 鼠标悬停的单元格
        /// </summary>
        public Cell mouseOverCell;

        /// <summary>
        /// 触摸开始的单元格
        /// </summary>
        public Cell touchBeganCell;

        /// <summary>
        /// 点击位置
        /// </summary>
        public Vector3 clickPosition;

        /// <summary>
        /// 射线
        /// </summary>
        private Ray ray;

        /// <summary>
        /// 射线命中
        /// </summary>
        private RaycastHit hit;

        /// <summary>
        /// 射线投射层
        /// </summary>
        // 地形块会在 Map / MapNoOutLine 之间随 LOD 切换，拾取必须同时接受两层，
        // 否则相机拉远后（块已切到 NoOutLine 层）鼠标点不到地图。
        private int rayCastLayer = Sango.Render.MapLayers.TerrainHitMask;

        /// <summary>
        /// 检查鼠标是否在地图单元格上
        /// </summary>
        /// <param name="ray">射线</param>
        /// <param name="hitPoint">命中点</param>
        /// <returns>单元格</returns>
        public Cell CheckMouseIsOnMapCell(Ray ray, out Vector3 hitPoint)
        {
            if (MapRender.Instance.IsTopView)
            {
                hitPoint = Vector3.zero;
                if (!viewPlane.Raycast(ray, out float depth)) return null;
                hitPoint = ray.GetPoint(depth);
                return Scenario.Cur.Map.GetCell(hitPoint);
            }
            // ① 先打模型：建筑/部队的 collider 仍在 Map 层，模型点选要优先于地形
            //    运行期旧地形块已不再创建（MapTerrain.Init 判断编辑态 / 回退开关），
            //    Map 层上只有模型 collider，命中即模型，不需要再区分"是不是旧地形"。
            if (Physics.Raycast(ray, out hit, 2000, rayCastLayer))
            {
                hitPoint = hit.point;
                return Scenario.Cur.Map.GetCell(hitPoint);
            }

            // ② 地形：用新管线的高度场求交（TerrainSango 的顶点高度在 GPU 位移，
            //    CPU 没有网格、做不出精确 collider，只能按同一份高度场做射线步进）
            if (Sango.Render.TerrainSango.TerrainSangoBootstrap.TryGetMapHit(ray, out hitPoint))
                return Scenario.Cur.Map.GetCell(hitPoint);

            // ③ 地形：共享资产管线（MapCellBatch）同样补一条高度场求交。
            //    远景 Instanced 接管后块 MeshRenderer 全关，且不可见块的网格会被空闲卸载、
            //    远景期间新可见的块不建 CPU 网格 —— 这几种状态下块的 MeshCollider 里没有三角形，
            //    ① 的 Physics.Raycast 会直接穿透（表现为"拉远后点不到地图"）。
            //    这里按与渲染同源的 vertexDatas 高度求交，命中点仍然是世界坐标，
            //    后续 GetCell 的逻辑完全不变。
            Sango.Render.MapRender mapRender = Sango.Render.MapRender.Instance;
            if (mapRender != null && mapRender.mapTerrain != null
                && mapRender.mapTerrain.TryGetMapHit(ray, out hitPoint))
                return Scenario.Cur.Map.GetCell(hitPoint);

            hitPoint = Vector3.zero;
            return null;
        }

        /// <summary>
        /// 检查鼠标是否在地图单元格上
        /// </summary>
        /// <param name="mousePosition">鼠标位置</param>
        /// <param name="hitPoint">命中点</param>
        /// <returns>单元格</returns>
        /// <summary>主相机缓存：Camera.main 内部要走一次查找，别放在每帧的悬停路径里反复取。
        /// 相机被销毁时 Unity 的 != null 会返回 true（假空），因此这里会自然重新获取。</summary>
        Camera cachedMainCamera;

        public Cell CheckMouseIsOnMapCell(Vector3 mousePosition, out Vector3 hitPoint)
        {
            if (cachedMainCamera == null)
                cachedMainCamera = Camera.main;

            if (cachedMainCamera == null)
            {
                hitPoint = Vector3.zero;
                return null;
            }

            ray = cachedMainCamera.ScreenPointToRay(mousePosition);
            return CheckMouseIsOnMapCell(ray, out hitPoint);
        }

        /// <summary>
        /// 地图手势与双指轻点
        /// </summary>
        MapGestureController gesture;
        TwoFingerTap twoFingerTap;
        bool twoFinger, blockedTouch, strategyPress;
        int first, second;
        static float ShortSide => Mathf.Min(Screen.width, Screen.height);

        /// <summary>
        /// 是否正在拖动
        /// </summary>
        bool isDragMoving = false;

        /// <summary>
        /// 是否正在旋转
        /// </summary>
        bool isRotateMoving = false;

        /// <summary>
        /// 旋转位置
        /// </summary>
        Vector3 rotatePosition;

        /// <summary>
        /// 拖动位置
        /// </summary>
        Vector3 dragPosition;

        /// <summary>
        /// 世界平面拖动位置
        /// </summary>
        Vector3 worldPlaneDragPosition;

        /// <summary>
        /// 这次触摸是否已经发出过 ClickDown（用来保证 ClickUp 恰好配对一次）。
        /// 安卓上触摸随时可能被系统取消，取消时必须走一次收尾，
        /// 否则拖动状态会一直停在"正在移动/旋转"。
        /// </summary>
        bool clickDownPushed;

        /// <summary>
        /// 处理单元格悬停
        /// </summary>
        public void HandleOverCell()
        {
            if (Scenario.Cur == null) return;
            // 分帧加载期间 Map 会先被创建（阶段1），HexWorld 要等到阶段4读取地图二进制才建立。
            // 这几帧里上一局的地图碰撞体还留在场景中（退出剧本不销毁地图渲染），
            // 射线一旦命中就会走到 Map.GetCell(hitPoint)，必须连 HexWorld 一起挡住。
            if (Scenario.Cur.Map == null || Scenario.Cur.Map.HexWorld == null) return;

            if (MapRender.Instance.IsTopView)
            {
                if (mouseOverCell != null) onCellOverExit?.Invoke(mouseOverCell);
                mouseOverCell = null;
                return;
            }

            Cell overCell = CheckMouseIsOnMapCell(Input.mousePosition, out Vector3 hitPoint);
            if (overCell != mouseOverCell)
            {
                if (mouseOverCell != null)
                    onCellOverExit?.Invoke(mouseOverCell);
                mouseOverCell = overCell;
                if (mouseOverCell != null)
                    onCellOverEnter?.Invoke(mouseOverCell);
            }
            else if (overCell == null && overCell == mouseOverCell)
            {
                onCellOverExit?.Invoke(overCell);
            }
            else
            {
                onCellOverStay?.Invoke(overCell, hitPoint, IsOverUI());
            }
        }

        /// <summary>
        /// 点击安全距离平方
        /// </summary>
        float clickSafeSqrDistance = 100;

        /// <summary>
        /// 处理Windows事件
        /// </summary>
        public void HandleWindowsEvent()
        {
            if (Input.GetMouseButton(0) && !isRotateMoving)
            {
                if (Input.GetMouseButtonDown(0))
                {
                    bool isOverUI = IsOverUI();

                    clickPosition = Input.mousePosition;
                    strategyPress = MapRender.Instance.IsTopView;
                    if (!strategyPress) GameSystemManager.Instance.HandleEvent(CommandEventType.ClickDown, mouseOverCell, clickPosition, isOverUI);

                    if (controlType != ControlType.None)
                        return;

                    dragPosition = Input.mousePosition;

                    if (isOverUI)
                    {
                        isDragMoving = true;
                        return;
                    }

                    if (!strategyPress && (mouseOverCell == null || !mouseOverCell.IsEmpty()))
                        return;

                    //downSelectMapObject = CheckMouseIsOnMapObject(Input.mousePosition, out Vector3 hitPiont);
                    //if (downSelectMapObject != null)
                    //    return;

                    controlType = ControlType.Move;
                    ray = Camera.main.ScreenPointToRay(Input.mousePosition);
                    float dis;
                    if (viewPlane.Raycast(ray, out dis))
                        worldPlaneDragPosition = ray.GetPoint(dis);
                }
                else
                {
                    if (controlType != ControlType.Move)
                        return;

                    if (dragPosition != Input.mousePosition && (Input.mousePosition - dragPosition).sqrMagnitude >= clickSafeSqrDistance)
                    {
                        isDragMoving = true;

                        if (DragMoveViewEnabled && (strategyPress || GameSetting.Instance.MovementMode == 0))
                        {
                            ray = Camera.main.ScreenPointToRay(Input.mousePosition);
                            float dis;
                            if (viewPlane.Raycast(ray, out dis))
                            {
                                Vector3 newDragPos = ray.GetPoint(dis);
                                Vector3 offset = worldPlaneDragPosition - newDragPos;
                                MapRender.Instance.OffsetCamera(offset);
                            }
                        }
                        dragPosition = Input.mousePosition;
                    }
                }
            }
            else if (Input.GetMouseButtonUp(0) && !isRotateMoving)
            {
                //if (controlType != ControlType.Move)
                //    return;
                controlType = ControlType.None;
                bool isOverUI = IsOverUI();
                clickPosition = Input.mousePosition;

                if (strategyPress)
                {
                    strategyPress = false;
                    if (!isDragMoving && !isOverUI) StrategicTap(clickPosition);
                    isDragMoving = false;
                    return;
                }
                if (isDragMoving)
                {
                    isDragMoving = false;
                    GameSystemManager.Instance.HandleEvent(CommandEventType.ClickUp, mouseOverCell, clickPosition, isOverUI);
                    return;
                }
                OnClickWorld(isOverUI);
                GameSystemManager.Instance.HandleEvent(CommandEventType.ClickUp, mouseOverCell, clickPosition, isOverUI);

            }
            else if (Input.GetMouseButton(1) && !isDragMoving)
            {
                if (Input.GetMouseButtonDown(1))
                {
                    bool isOverUI = IsOverUI();
                    clickPosition = Input.mousePosition;
                    GameSystemManager.Instance.HandleEvent(CommandEventType.RClickDown, mouseOverCell, clickPosition, isOverUI);

                    rotatePosition = Input.mousePosition;
                    if (controlType != ControlType.None)
                        return;

                    if (isOverUI) return;

                    if (mouseOverCell != null && !mouseOverCell.IsEmpty())
                        return;

                    //downSelectMapObject = CheckMouseIsOnMapObject(Input.mousePosition, out Vector3 hitPiont);
                    //if (downSelectMapObject != null)
                    //    return;

                    controlType = ControlType.Rotate;
                }
                else
                {
                    if (controlType != ControlType.Rotate)
                        return;

                    if (rotatePosition != Input.mousePosition)
                    {
                        isRotateMoving = true;
                        if (RotateViewEnabled)
                        {
                            Vector3 delta = Input.mousePosition - rotatePosition;
                            MapRender.Instance.RotateCamera(delta);
                        }
                        rotatePosition = Input.mousePosition;
                    }
                }
            }
            else if (Input.GetMouseButtonUp(1) && !isDragMoving)
            {
                bool isOverUI = IsOverUI();
                clickPosition = Input.mousePosition;

                if (controlType != ControlType.Rotate)
                {
                    GameSystemManager.Instance.HandleEvent(CommandEventType.RClick, mouseOverCell, clickPosition, isOverUI);
                    GameSystemManager.Instance.HandleEvent(CommandEventType.RClickUp, mouseOverCell, clickPosition, isOverUI);
                    return;
                }

                controlType = ControlType.None;

                if (isRotateMoving)
                {
                    isRotateMoving = false;
                    GameSystemManager.Instance.HandleEvent(CommandEventType.RClickUp, mouseOverCell, clickPosition, isOverUI);
                    return;
                }
                OnRClickWorld();
                GameSystemManager.Instance.HandleEvent(CommandEventType.RClickUp, mouseOverCell, clickPosition, isOverUI);
            }
            else
            {
                if (ZoomViewEnabled && !IsOverUI())
                {
                    Vector2 scrollWheel = Input.mouseScrollDelta;
                    if (scrollWheel.y != 0)
                    {
                        MapRender.Instance.ZoomCamera(scrollWheel.y);
                    }
                }
            }
        }

        /// <summary>
        /// 处理移动事件
        /// </summary>
        public void HandleMobileEvent()
        {
            int count = Input.touchCount;
            if (count == 0 || count > 2)
            {
                EndTouch(blockedTouch || count > 2);
                twoFinger = strategyPress = false;
                blockedTouch = count > 2;
                twoFingerTap = default;
                return;
            }
            HandleTouches(Input.GetTouch(0), count == 2 ? Input.GetTouch(1) : (Touch?)null, Time.unscaledTime);
        }

        void HandleTouches(Touch touch, Touch? other, float now)
        {
            if (touch.phase == TouchPhase.Began && (!other.HasValue || other.Value.phase == TouchPhase.Began))
                twoFinger = blockedTouch = false;
            if (blockedTouch)
            {
                EndTouch(true);
                twoFingerTap = default;
                return;
            }
            bool waiting = twoFingerTap.WaitingForSecond;
            if (twoFingerTap.Step(touch, other, now, ShortSide, out Vector2 center))
            {
                twoFinger = false;
                if (!IsOverUI(first) && !IsOverUI(second)) HandleTwoFingerTap(center);
                return;
            }
            if (!other.HasValue)
            {
                if (twoFinger)
                {
                    if (twoFingerTap.Pending) return;
                    twoFinger = false;
                    EndTouch(false);
                    if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled) return;
                    controlType = ControlType.Move;
                    isDragMoving = true;
                    dragPosition = touch.position;
                    ray = Camera.main.ScreenPointToRay(touch.position);
                    if (viewPlane.Raycast(ray, out float depth)) worldPlaneDragPosition = ray.GetPoint(depth);
                    return;
                }

                // 有些菜单在 ClickDown 就关闭，先等第二指，单指抬起或开始拖动时立即补发。
                if (waiting && !twoFingerTap.WaitingForSecond && !strategyPress && touch.phase != TouchPhase.Canceled)
                    TouchClickDown(dragPosition, false);

                if (touch.phase == TouchPhase.Began)
                {
                    bool isOverUI = IsOverUI(touch.fingerId);
                    blockedTouch = isOverUI;
                    strategyPress = MapRender.Instance.IsTopView;
                    if (isOverUI && !strategyPress) TouchClickDown(touch.position, true);

                    dragPosition = touch.position;
                    isDragMoving = false;

                    if (isOverUI)
                    {
                        isDragMoving = true;
                        return;
                    }

                    touchBeganCell = strategyPress ? null : CheckMouseIsOnMapCell(touch.position, out _);
                    if (touchBeganCell != null && !touchBeganCell.IsEmpty())
                    {
                        return;
                    }

                    controlType = ControlType.Move;
                    ray = Camera.main.ScreenPointToRay(touch.position);
                    float dis;
                    if (viewPlane.Raycast(ray, out dis))
                        worldPlaneDragPosition = ray.GetPoint(dis);
                }
                else if (touch.phase == TouchPhase.Moved)
                {
                    if (controlType != ControlType.Move)
                        return;

                    if (!dragPosition.Equals(touch.position))
                    {
                        Vector3 touchPos = touch.position;
                        float threshold = ShortSide * TwoFingerTap.DragThreshold;
                        if (isDragMoving || (dragPosition - touchPos).sqrMagnitude >= threshold * threshold)
                        {
                            isDragMoving = true;

                            if (DragMoveViewEnabled)
                            {
                                ray = Camera.main.ScreenPointToRay(touch.position);
                                float dis;
                                if (viewPlane.Raycast(ray, out dis))
                                {
                                    Vector3 newDragPos = ray.GetPoint(dis);
                                    Vector3 offset = worldPlaneDragPosition - newDragPos;
                                    MapRender.Instance.OffsetCamera(offset);
                                }
                            }
                            dragPosition = touch.position;
                        }
                    }
                }
                else if (touch.phase == TouchPhase.Ended)
                {
                    //if (controlType != ControlType.Move)
                    //    return;

                    bool isOverUI = IsOverUI(touch.fingerId);

                    if (strategyPress || MapRender.Instance.IsTopView)
                    {
                        if (strategyPress && !isOverUI && !isDragMoving) StrategicTap(touch.position);
                        strategyPress = false;
                        EndTouch(isOverUI);
                        return;
                    }
                    if (!clickDownPushed && !isDragMoving) return;
                    if (isDragMoving)
                    {
                        EndTouch(isOverUI);
                        return;
                    }
                    clickDownPushed = false;
                    controlType = ControlType.None;
                    UpdateTouchTarget(touch.position);
                    OnClickWorld(isOverUI);
                    GameSystemManager.Instance.HandleEvent(CommandEventType.ClickUp, mouseOverCell, dragPosition, isOverUI);

                }
                else if (touch.phase == TouchPhase.Canceled)
                {
                    // 触摸被系统取消：切后台/来电、下拉通知栏、侧滑返回、多指误触等，安卓上很常见。
                    //
                    // 这里以前完全不处理，于是：
                    //   · Began 发出的 ClickDown 永远等不到 ClickUp；
                    //   · controlType 停在 Move/Rotate、isDragMoving/isRotateMoving 留真，
                    //     后续手指的 Moved 会被当成上一次手势的延续，地图拖不动，甚至看起来"点了没反应"。
                    //
                    // 抬手动作不算点击，所以只收尾，不调用 OnClickWorld。
                    EndTouch(IsOverUI(touch.fingerId));
                }
            }
            else
            {
                Touch a = touch, b = other.Value;
                if (twoFinger && b.fingerId == first) (a, b) = (b, a);
                bool newPair = !twoFinger || first != a.fingerId || second != b.fingerId ||
                    a.phase == TouchPhase.Began || b.phase == TouchPhase.Began;
                if (newPair)
                {
                    EndTouch(false);
                    strategyPress = false;
                    twoFinger = true;
                    first = a.fingerId;
                    second = b.fingerId;
                    blockedTouch = IsOverUI(first) || IsOverUI(second);
                    if (blockedTouch) twoFingerTap = default;
                    gesture.Begin(a.position, b.position);
                    return;
                }
                // 轻微抖动不转动镜头。超过阈值后 Step 从落指位置累计位移。
                if (twoFingerTap.Pending) return;
                if (a.phase == TouchPhase.Ended || a.phase == TouchPhase.Canceled ||
                    b.phase == TouchPhase.Ended || b.phase == TouchPhase.Canceled) return;

                Vector2 rotation = gesture.Step(a.position, b.position, ShortSide, out float logZoom);
                var controller = MapRender.Instance.mapTopView;
                if (ZoomViewEnabled && logZoom != 0)
                    controller?.Zoom(logZoom * GameSetting.Instance.ZoomSensitivity, (a.position + b.position) * .5f);
                if (RotateViewEnabled && rotation != Vector2.zero) controller?.Rotate(rotation);
            }
        }

        void TouchClickDown(Vector2 position, bool isOverUI)
        {
            GameSystemManager.Instance.HandleEvent(CommandEventType.ClickDown, mouseOverCell, position, isOverUI);
            clickDownPushed = true;
        }

        void UpdateTouchTarget(Vector2 screen)
        {
            touchBeganCell = CheckMouseIsOnMapCell(screen, out _);
            if (touchBeganCell != mouseOverCell)
            {
                if (mouseOverCell != null) onCellOverExit?.Invoke(mouseOverCell);
                mouseOverCell = touchBeganCell;
                if (mouseOverCell != null) onCellOverEnter?.Invoke(mouseOverCell);
            }
            else if (touchBeganCell != null)
            {
                onCellOverExit?.Invoke(touchBeganCell);
            }
            clickPosition = screen;
        }

        void HandleTwoFingerTap(Vector2 center)
        {
            if (MapRender.Instance.IsTopView) return;
            UpdateTouchTarget(center);
            var manager = GameSystemManager.Instance;
            var command = manager.CurrentCommand;
            manager.HandleEvent(CommandEventType.RClickDown, mouseOverCell, clickPosition, false);
            // 按下已关闭当前菜单时，不要让同一次点击再打开下层菜单。
            if (manager.CurrentCommand == command) OnRClickWorld(false);
            manager.HandleEvent(CommandEventType.RClickUp, mouseOverCell, clickPosition, false);
        }

        void StrategicTap(Vector2 screen)
        {
            var map = MapRender.Instance;
            if (!map.IsTopView || GameSystemManager.Instance.CurrentCommand != null) return;
            if (map.mapTopView.TrySelectMarker?.Invoke(screen) == true) return;
            Ray tap = map.mapCamera.camera.ScreenPointToRay(screen);
            if (viewPlane.Raycast(tap, out float distance))
            {
                Vector3 point = tap.GetPoint(distance);
                if (Scenario.Cur.Map.GetCell(point) != null) map.mapTopView.Focus(point);
            }
        }

        /// <summary>
        /// 触摸以"被系统取消"的方式收尾时复位输入状态，并补发一次 ClickUp。
        /// 见 HandleMobileEvent 里 TouchPhase.Canceled 分支的说明。
        /// </summary>
        void EndTouch(bool isOverUI)
        {
            controlType = ControlType.None;
            isDragMoving = false;
            isRotateMoving = false;
            FlushClickUp(isOverUI);
        }

        /// <summary>
        /// 补发一次 ClickUp（只做收尾，不触发点击动作），与 Began 时发出的 ClickDown 配对。
        ///
        /// 目前工程内没有任何 CommandEventType.ClickUp 的处理者，所以补发不会误触发业务；
        /// 它的意义是保持"一次按下对应一次抬起"的约定，配合 EndTouch 把输入状态复位干净。
        /// </summary>
        void FlushClickUp(bool isOverUI)
        {
            if (!clickDownPushed) return;
            clickDownPushed = false;
            GameSystemManager.Instance.HandleEvent(CommandEventType.ClickUp, mouseOverCell, dragPosition, isOverUI);
        }

        /// <summary>
        /// 按键标志数组
        /// </summary>
        bool[] keyFlags = new bool[4];

        /// <summary>
        /// 是否有按键按下
        /// </summary>
        bool hasKey = false;

        /// <summary>
        /// 键盘移动相机
        /// </summary>
        /// <returns>是否有按键按下</returns>
        private bool MoveCameraKeyBoard()
        {
            if (!KeyboardMoveEnabled) return true;

            if (hasKey)
            {
                Array.Clear(keyFlags, 0, 4);
                hasKey = false;
            }

            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow))//(Input.GetAxis("Horizontal")<0)
            {
                keyFlags[0] = true;
                hasKey = true;
            }

            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow))
            {
                keyFlags[1] = true;
                hasKey = true;
            }
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow))
            {
                keyFlags[2] = true;
                hasKey = true;
            }
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow))
            {
                keyFlags[3] = true;
                hasKey = true;
            }

            if (hasKey)
            {
                MapRender.Instance.MoveCameraKeyBoard(keyFlags);
                if (controlType == ControlType.Move)
                    controlType = ControlType.None;
            }

            return hasKey;
        }

        /// <summary>
        /// 边界宽度
        /// </summary>
        float boderWidth = 10;

        /// <summary>
        /// 处理边界移动相机
        /// </summary>
        public void HandleBorderMoveCamera()
        {
            // 编辑器 / 非 Windows 平台下整体禁用边界推屏 —— 这是**有意的平台分流**，
            // 但 `return` 之后的代码在这些平台下必然不可达，编译器会报 CS0162。
            // 这里就地屏蔽该警告，保持"一个方法、一段实现"的可读性，
            // 而不是把整个方法体塞进 #if 里。
#pragma warning disable 162   // 下面 return 之后整段在非 Windows 平台不可达；方法末尾 restore
#if UNITY_EDITOR || !UNITY_STANDALONE_WIN
            return;
#endif

            if (!BorderMoveViewEnabled || GameSetting.Instance.MovementMode == 0) return;

            int sWidth = UnityEngine.Screen.width;
            int sHeight = UnityEngine.Screen.height;

            if (hasKey)
            {
                Array.Clear(keyFlags, 0, 4);
                hasKey = false;
            }

            // 左下0,0 右上max max
            // 上 height > 
            if (Input.mousePosition.y > sHeight - boderWidth)
            {
                // 上
                keyFlags[2] = true;
                hasKey = true;
            }
            else if (Input.mousePosition.y < boderWidth)
            {
                // 下
                keyFlags[3] = true;
                hasKey = true;
            }

            if (Input.mousePosition.x > sWidth - boderWidth)
            {
                // 右
                keyFlags[1] = true;
                hasKey = true;
            }
            else if (Input.mousePosition.x < boderWidth)
            {
                // 左
                keyFlags[0] = true;
                hasKey = true;
            }

            if (hasKey)
            {
                MapRender.Instance.MoveCameraKeyBoard(keyFlags);
                if (controlType == ControlType.Move)
                    controlType = ControlType.None;
            }

#pragma warning restore 162
        }

        /// <summary>
        /// 更新
        /// </summary>
        public void Update()
        {
            GameSystemManager.Instance.Update();

#if UNITY_STANDALONE_WIN || UNITY_EDITOR
            HandleOverCell();
#endif
            if (!Enabled) return;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR
            HandleWindowsEvent();
            MoveCameraKeyBoard();
            HandleBorderMoveCamera();
#else
            HandleMobileEvent();
#endif

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                OnCancel();
            }

            HandleStrategyMapKey();

        }

        /// <summary>
        /// 战略地图快捷键：
        /// Ctrl + M 打开 / 关闭「大地图预览」窗口；
        /// Ctrl + B 切换州（地域）边界；
        /// Ctrl + G 切换是否在三维地表上叠加势力色。
        /// 与 UI 按钮走的是同一套入口（MapRender.ShowStrategyMap / ShowStrategyAreaBorder）。
        /// </summary>
        void HandleStrategyMapKey()
        {
            if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl))
                return;

            // Ctrl + M：大地图预览窗口
            if (Input.GetKeyDown(KeyCode.M))
            {
                Window window = Window.Instance;
                if (window != null)
                {
                    if (window.IsOpen("window_strategy_map"))
                        window.Close("window_strategy_map");
                    else
                        window.Open("window_strategy_map");
                }
                return;
            }

            MapRender mapRender = MapRender.Instance;
            if (mapRender == null || mapRender.mapStrategyMap == null)
                return;

            // Ctrl + B：地域边界（城池辖区界线）
            if (Input.GetKeyDown(KeyCode.B))
                mapRender.mapStrategyMap.SetAreaBorderVisible(!mapRender.mapStrategyMap.showAreaBorder);

            // Ctrl + G：地表叠加势力色
            if (Input.GetKeyDown(KeyCode.G))
                mapRender.mapStrategyMap.SetVisible(!mapRender.mapStrategyMap.IsVisible);
        }

        /// <summary>
        /// 点击世界
        /// </summary>
        public void OnClickWorld(bool isOverUI)
        {
            if (MapRender.Instance.IsTopView) return;
            if (onClickHandle != null && mouseOverCell != null)
            {
                onClickHandle.Invoke(mouseOverCell);
                return;
            }
            if (mouseOverCell != null)
                GameSystemManager.Instance.HandleEvent(CommandEventType.Click, mouseOverCell, clickPosition, isOverUI);
        }

        /// <summary>
        /// 右键点击世界
        /// </summary>
        public void OnRClickWorld()
        {
            OnRClickWorld(IsOverUI());
        }

        void OnRClickWorld(bool isOverUI)
        {
            if (MapRender.Instance.IsTopView) return;
            if (onRClickHandle != null && mouseOverCell != null)
            {
                onRClickHandle.Invoke(mouseOverCell);
                return;
            }

            if (mouseOverCell != null)
                GameSystemManager.Instance.HandleEvent(CommandEventType.RClick, mouseOverCell, clickPosition, isOverUI);
        }

        /// <summary>
        /// 取消操作
        /// </summary>
        public void OnCancel()
        {
            if (onCancelHandle != null)
            {
                onCancelHandle.Invoke();
                return;
            }

            GameSystemManager.Instance.HandleEvent(CommandEventType.Cancel, null, clickPosition, false);
            //Sango.Render.UI.ContextMenu.Close();
        }

    }
}
