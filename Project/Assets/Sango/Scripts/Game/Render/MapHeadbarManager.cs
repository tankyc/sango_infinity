using System.Collections.Generic;
using UnityEngine;
using Sango.UI;

namespace Sango.Render
{
    // 只恢复本次换季实际关掉的画布，保留迷雾、用户设置和对象池的显隐状态。
    internal struct SeasonCanvasVisibility
    {
        Canvas disabledCanvas;

        internal void SetHidden(Transform root, bool hidden)
        {
            if (hidden)
            {
                if (root != null && root.TryGetComponent(out Canvas canvas) && canvas.enabled)
                {
                    disabledCanvas = canvas;
                    canvas.enabled = false;
                }
                return;
            }

            if (disabledCanvas != null)
                disabledCanvas.enabled = true;
            disabledCanvas = null;
        }
    }

    /// <summary>
    /// 地图头顶状态条（部队 / 城市 / 关隘 / 港口 / 设施）的集中驱动。
    ///
    /// 【为什么需要它】
    /// 原先每个 headbar 上各挂一个 <see cref="BillboardUI"/>，各自在自己的 Update 里做
    /// <c>LookAt</c>、缩放与偏移计算。地图一拉开，同屏 headbar 动辄上百个，于是每帧产生：
    ///   ① 上百次 MonoBehaviour.Update 调用；
    ///   ② 上百次 <c>transform.localPosition / localScale / rotation</c> 写入 ——
    ///      而 headbar 自身就是一个 World Space Canvas，每一次 transform 变化都会把
    ///      该 Canvas 标脏并触发重建批次，这是"地图一移动就掉帧"的主要来源之一。
    ///
    /// 头顶条随父节点移动，只在变焦时重算局部偏移和基础缩放。
    /// 朝向和远景补偿分别判定，横向平移不需要重写整个 Canvas 的 Transform。
    ///
    /// 【与 BillboardUI 的关系】
    /// 仍复用 BillboardUI 上已经配好的 <c>initScale / scaleFactor / offsetFactor / cacheOffset</c>
    /// 四个参数（美术在 prefab 上调好的值），只是把它的 <c>Update</c> 关掉，改为读取参数后统一计算。
    ///
    /// 【远景屏幕保底】在上面这套插值之外，再乘一个按**每个 headbar 自己的视深**算出的放大系数，
    /// 保证镜头拉远时不会小到读不出字（比例见 <see cref="minScreenHeightRatio"/>）。
    /// 近景算出的系数恒为 1，因此除"远景不再无限缩小"外，观感与原先一致。
    ///
    /// 【不合并 Canvas 的原因】
    /// headbar 每帧要跟随 3D 锚点移动，一旦合并进同一个 Canvas，任何一次位置写入都会让
    /// 整张 Canvas（全部 headbar）重新合批，代价比现在的小 Canvas 更高。所以这里保留
    /// "一个 headbar 一个 World Space Canvas"的结构，只消除重复的驱动开销。
    /// </summary>
    public class MapHeadbarManager : MonoBehaviour
    {
        /// <summary>
        /// 一个已注册的头顶状态条。
        /// </summary>
        class Entry
        {
            /// <summary>headbar 根节点（World Space Canvas 的 Transform）</summary>
            public Transform headbar;

            /// <summary>世界空间锚点，通常是模型根节点</summary>
            public Transform anchor;

            /// <summary>参数来源；可能为空（此时沿用它注册时的 localPosition）</summary>
            public BillboardUI billboard;

            /// <summary>
            /// 注册时刻的局部偏移。BillboardUI 存在时该值会被其 offsetFactor 覆盖（与原实现一致），
            /// 只有 prefab 上没有 BillboardUI 时才作为固定偏移使用。
            /// </summary>
            public Vector3 baseOffset;
            public int squareCityRadius;

            /// <summary>尚未施加远景补偿的预设缩放。首次注册或重新显示时重算。</summary>
            public Vector3 baseScale;
            public bool needsLayout;

            /// <summary>
            /// headbar 自身的高度（<see cref="RectTransform.rect"/> 的高度，单位 = 施加缩放前的世界单位）。
            /// 远景"屏幕保底"要用它反推当前在屏幕上占多少像素，Attach 时取一次即可
            /// （对象池复用会换 prefab 尺寸，所以重复注册时也要重取）。
            /// </summary>
            public float localHeight;
            public SeasonCanvasVisibility seasonVisibility;
        }

        static MapHeadbarManager instance;
        static bool seasonHidden;

        internal static void SetSeasonHidden(bool hidden)
        {
            seasonHidden = hidden;
            if (instance == null) return;
            foreach (Entry entry in instance.entries)
                entry.seasonVisibility.SetHidden(entry.headbar, hidden);
        }

        void OnDestroy()
        {
            foreach (Entry entry in entries)
                entry.seasonVisibility.SetHidden(entry.headbar, false);
        }

        /// <summary>
        /// 全局单例。首次访问时自动创建，随场景卸载一起销毁（销毁后再次访问会重建）。
        /// </summary>
        public static MapHeadbarManager Instance
        {
            get
            {
                if (instance == null)
                {
                    GameObject go = new GameObject("MapHeadbarManager");
                    instance = go.AddComponent<MapHeadbarManager>();
                }
                return instance;
            }
        }

        /// <summary>已注册的 headbar 列表，容量按常见同屏数量预分配，避免运行期扩容</summary>
        readonly List<Entry> entries = new List<Entry>(160);

        float lastFactor = float.NaN;
        Quaternion lastRotation;
        float lastDepthOrigin, lastMinHeight;
        bool lastPerspective;

        /// <summary>预设参数变化时重算所有状态条的局部布局。</summary>
        bool forceRefresh = true;

        /// <summary>
        /// 远景保底：headbar 在屏幕上至少占**屏幕高度**的这个比例（0 = 关闭保底）。
        ///
        /// <para>
        /// 【为什么需要】headbar 是 World Space Canvas，屏幕尺寸与相机视深成反比：
        /// 拉到最远（<see cref="MapCamera.cur_distance"/> 630）时只剩近景的 1/3 左右，
        /// 名字基本读不出来。仅靠 <see cref="BillboardUI.scaleFactor"/> 的两端插值补不回来，
        /// 因为同屏 headbar 的视深并不一致（地图边缘比中心远得多）。
        /// </para>
        /// <para>
        /// 这里对**每个 headbar 各自的视深**算一次投影后的像素高度，低于阈值就等比放大到阈值。
        /// 因此保底是按"屏幕像素比"而不是"世界距离"给的，换分辨率、改 FOV 都不会失真；
        /// 只放大不缩小 —— 近景像素本来就够，算出来的系数恒为 1。
        /// </para>
        /// <para>
        /// 【取值依据】按现有 prefab 标定（fov 30、1080p）：
        /// 城池条 rect 高 43、scaleFactor 0.2→0.4；部队条 rect 高 55.5、scaleFactor 0.15→0.35。
        /// 锚点恰好落在镜头观察距离上时，最远处约剩 5.1% / 5.7% 屏高（≈55~62 px），
        /// 但画面上方那些 headbar 的视深更大，会掉到 3% 以下 —— 那才是真正看不清的一批。
        /// 取 5%（1080p ≈ 54 px）等于"最远处保持现有观感，只把更远的抬回来"；
        /// 想更醒目调到 0.06~0.08，只想救最边缘的调到 0.03。
        /// </para>
        /// </summary>
        public static float minScreenHeightRatio = 0.05f;

        /// <summary>
        /// 注册一个 headbar。锚点取 headbar 当前的父节点（调用方已把 headbar 挂到模型下）。
        /// </summary>
        /// <param name="headbar">headbar 根对象</param>
        /// <param name="squareCityRadius">方城半径。普通建筑和部队沿用预制体偏移。</param>
        public static void Attach(GameObject headbar, int squareCityRadius = 0)
        {
            if (headbar == null)
                return;

            if (headbar.transform.parent != null)
                Instance.Register(headbar, squareCityRadius);
        }

        internal void Register(GameObject headbar, int squareCityRadius = 0)
        {
            Transform root = headbar.transform;
            Entry e = null;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].headbar != root) continue;
                e = entries[i];
                break;
            }

            if (e == null)
            {
                e = new Entry { headbar = root };
                entries.Add(e);
            }
            e.anchor = root.parent;
            e.billboard = headbar.GetComponent<BillboardUI>();
            e.baseOffset = root.localPosition;
            e.squareCityRadius = squareCityRadius;
            e.localHeight = GetLocalHeight(headbar);
            e.needsLayout = true;

            // 关掉各自的 Update：朝向与缩放改由本管理器统一计算
            if (e.billboard != null)
                e.billboard.enabled = false;

            if (seasonHidden)
                e.seasonVisibility.SetHidden(e.headbar, true);
        }

        /// <summary>
        /// 注销一个 headbar。必须在 <see cref="PoolManager.Recycle"/> 之前调用，
        /// 否则回收后的对象会被本管理器继续驱动（位置错乱且白白标脏 Canvas）。
        /// </summary>
        /// <param name="headbar">headbar 根对象</param>
        public static void Detach(GameObject headbar)
        {
            if (headbar == null)
                return;

            if (instance == null)
                return;

            Transform t = headbar.transform;
            List<Entry> list = instance.entries;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].headbar == t)
                {
                    list[i].seasonVisibility.SetHidden(t, false);
                    list.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// 请求下一帧全量刷新（例如相机被整体切换、headbar 参数被改动）。
        /// </summary>
        public static void RefreshAll()
        {
            if (instance != null)
                instance.forceRefresh = true;
        }

        void LateUpdate()
        {
            if (entries.Count == 0) return;
            var mapCamera = MapRender.Instance?.mapCamera;
            if (mapCamera?.camera != null)
                Refresh(mapCamera.camera, mapCamera.cameraDistanceFactor);
        }

        internal void Refresh(Camera current, float factor)
        {
            if (seasonHidden) return;

            bool layoutChanged = forceRefresh || lastFactor != factor;
            lastFactor = factor;
            forceRefresh = false;

            // 屏幕高度占比 = 世界高度 × 投影矩阵纵向尺度 / (2 × 视深)，正交时视深取 1。
            // 直接读取实际投影，同时覆盖 FOV、自定义投影和正交缩放。
            current.transform.GetPositionAndRotation(out var origin, out var rotation);
            var forward = rotation * Vector3.forward;
            bool perspective = !current.orthographic;
            float vertical = Mathf.Abs(current.projectionMatrix.m11);
            float minHeight = vertical > 0.00001f ? 2f * minScreenHeightRatio / vertical : 0f;
            // 横向平移不会改变视深。只在朝向、投影或沿观察方向的位置变化时检查全部状态条。
            float depthOrigin = perspective && minHeight > 0f ? Vector3.Dot(origin, forward) : 0f;
            bool viewChanged = layoutChanged || !rotation.Equals(lastRotation)
                || lastDepthOrigin != depthOrigin || lastMinHeight != minHeight || lastPerspective != perspective;
            lastRotation = rotation;
            lastDepthOrigin = depthOrigin;
            lastMinHeight = minHeight;
            lastPerspective = perspective;

            for (int i = entries.Count - 1; i >= 0; i--)
            {
                Entry e = entries[i];
                Transform hb = e.headbar;
                if (hb == null || e.anchor == null)
                {
                    e.seasonVisibility.SetHidden(hb, false);
                    entries.RemoveAt(i);
                    continue;
                }

                // 仅消费由本管理器驱动的状态条标记。父模型移动、旋转或缩放也会使子节点变脏。
                // 不清空单位锚点的标记，其他系统仍可独立追踪锚点。
                bool moved = hb.hasChanged;
                if (!viewChanged && !e.needsLayout && !moved) continue;
                if (!hb.gameObject.activeInHierarchy)
                {
                    e.needsLayout = true;
                    continue;
                }
                if (moved) hb.hasChanged = false;

                if (layoutChanged || e.needsLayout || e.squareCityRadius > 0)
                {
                    BillboardUI b = e.billboard;
                    Vector3 offset = e.baseOffset;
                    e.baseScale = Vector3.one;
                    if (b != null)
                    {
                        offset = b.cacheOffset + Vector3.Lerp(b.offsetFactor, Vector3.zero, factor);
                        e.baseScale = b.initScale * Mathf.Lerp(b.scaleFactor.x, b.scaleFactor.y, factor);
                    }
                    // 固定高度的城名在俯视时会压在主殿上。沿屏幕上方让出后街，
                    // 最多上移四成屏高，使对准城心的近景仍能看到兵力。
                    if (e.squareCityRadius > 0)
                    {
                        float depth = perspective ? Mathf.Max(.01f, Vector3.Dot(e.anchor.position - origin, forward)) : 1f;
                        float rise = (e.squareCityRadius * 20f + 7f) * Mathf.Abs(forward.y) + 15f;
                        float limit = .8f * depth / Mathf.Max(.001f, vertical);
                        offset = e.anchor.InverseTransformDirection(rotation * Vector3.up) *
                            Mathf.Min(rise,limit / Mathf.Max(.001f,Mathf.Abs(e.anchor.lossyScale.y)));
                    }
                    if (hb.localPosition != offset) hb.localPosition = offset;
                    e.needsLayout = false;
                }

                // 直接比较世界朝向，父模型转向时同样能保持文字正对相机。
                if (hb.rotation != rotation) hb.rotation = rotation;
                Vector3 scale = e.baseScale;
                if (minHeight > 0f && e.localHeight > 0f && scale.y > 0f)
                {
                    float depth = perspective ? Mathf.Max(.01f, Vector3.Dot(e.anchor.position - origin, forward)) : 1f;
                    float parentScale = Mathf.Abs(e.anchor.lossyScale.y);
                    float height = e.localHeight * scale.y * (parentScale > 0f ? parentScale : 1f);
                    float target = minHeight * depth;
                    if (target > height) scale *= target / height;
                }
                if (hb.localScale != scale) hb.localScale = scale;
            }
        }

        /// <summary>
        /// 取 headbar 的本地高度（World Space Canvas 根 RectTransform 的 rect 高度）。
        /// 取不到（没有 RectTransform）时返回 0，表示该 headbar 不参与屏幕保底。
        /// </summary>
        /// <param name="headbar">headbar 根对象</param>
        /// <returns>rect 高度；无法取得返回 0</returns>
        static float GetLocalHeight(GameObject headbar)
        {
            if (headbar == null)
                return 0f;
            RectTransform rt = headbar.transform as RectTransform;
            if (rt == null)
                rt = headbar.GetComponent<RectTransform>();
            return rt != null ? rt.rect.height : 0f;
        }
    }
}
