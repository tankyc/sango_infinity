using Sango.Core;
using Sango.Render;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Sango.UI
{
    public partial class UIMiniMap : IPointerDownHandler, IPointerClickHandler, IDragHandler, IBeginDragHandler, IEndDragHandler
    {
        const string ScaleKey = "MiniMap.Zoom";
        static readonly float[] Ranges = { 200, 140, 100, 70, 50 };
        [Min(0)] public int mapEdgeCropCells;
        readonly MiniMapTextures textures = new MiniMapTextures();
        Vector3[] corners = new Vector3[4];
        Plane ground = new Plane(Vector3.up, Vector3.zero);
        [SerializeField] MiniMapDisc viewport;
        [SerializeField] RectTransform crop;
        [SerializeField] RawImage terrain;
        [SerializeField] RawImage compass;
        [Tooltip("外框使用这张默认图时允许外部地图图片覆盖。直接更换 Compass 的 Texture 可固定样式。")]
        [SerializeField] Texture defaultFrame;
        [SerializeField] Button plus, minus;
        [SerializeField] Text scaleText;
        float lineWidth, lastDiameter;
        Color terrainTint;
        MiniMapProjection projection, pressProjection;
        bool dirty = true, showPorts = true;
        int level, pointer = int.MinValue;
        float range, previousRange, animation;

        void InitRadar()
        {
            if (compass.texture == defaultFrame)
            {
                var frame = Sango.Loader.ObjectLoader.LoadObject<Texture>("Assets/Map/Default/map_minimap_frame", false, true);
                if (frame != null) compass.texture = frame;
            }
            terrainTint = terrain.color;
            lineWidth = drawLine.line.size;
            drawLine.line.dataPoints.Clear();
            for (int i = 0; i < 5; i++) drawLine.line.AddPoint(Vector3.zero);
            level = Mathf.Clamp(PlayerPrefs.GetInt(ScaleKey, 2), 0, Ranges.Length-1);
            range = previousRange = Ranges[level];
            animation = 1;
            UpdateButtons();
        }

        public void ZoomIn() => ChangeLevel(1);
        public void ZoomOut() => ChangeLevel(-1);

        public void ResetNorth()
        {
            if (!GameController.Instance.Enabled || !GameController.Instance.RotateViewEnabled ||
                GameSystemManager.Instance.CurrentCommand != null) return;
            MapRender.Instance.mapTopView?.ResetNorth();
        }

        void ChangeLevel(int direction)
        {
            previousRange = range;
            animation = 0;
            level = Mathf.Clamp(level + direction, 0, Ranges.Length-1);
            PlayerPrefs.SetInt(ScaleKey,level);
            UpdateButtons();
        }

        void UpdateButtons()
        {
            plus.interactable = level < Ranges.Length-1;
            minus.interactable = level > 0;
            scaleText.text = Ranges[level].ToString("0") + "格";
        }

        void ResetRadar(Scenario scenario)
        {
            mapBounds.sizeDelta = new Vector2(scenario.Map.Width, scenario.Map.Height);
            terrain.texture = textures.Load(MapRender.Instance);
            terrain.color = terrain.texture == Texture2D.whiteTexture ? terrainTint * new Color(.28f,.32f,.30f) : terrainTint;
            terrain.enabled = true;
            pointer = int.MinValue;
            dirty = true;
        }

        void OnEnable() => dirty = true;
        void OnDisable() => pointer = int.MinValue;

        void LateUpdate()
        {
            var camera = MapRender.Instance?.mapCamera;
            if (camera?.camera == null || Scenario.Cur?.Map == null || viewport == null) return;
            if (animation < 1)
            {
                animation = Mathf.Min(1, animation + Time.unscaledDeltaTime / .15f);
                range = Mathf.SmoothStep(previousRange, Ranges[level], animation);
                dirty = true;
            }
            float diameter = viewport.Diameter;
            if (diameter <= 0 || (!dirty && diameter == lastDiameter)) return;
            lastDiameter = diameter;
            dirty = false;
            float grid = Scenario.Cur.Map.GridSize;
            projection = new MiniMapProjection(mapBounds.sizeDelta, grid, camera.position, camera.lookRotate.y,
                diameter, range, mapEdgeCropCells);
            crop.sizeDelta = projection.Size - Vector2.one * (2 * projection.Crop);
            crop.localScale = Vector3.one * projection.Scale;
            crop.localRotation = compass.rectTransform.localRotation = projection.Rotation;
            crop.anchoredPosition = projection.Rotation * (-projection.Center * projection.Scale);
            float iconScale = 1f / projection.Scale;
            for (int i = 0; i < mapCityNodes.Count; i++)
            {
                var node = mapCityNodes[i];
                node.image.rectTransform.localScale = node.baseScale * iconScale;
                node.image.enabled = node.city.IsCity() || (showPorts && level > 0);
            }
            for (int i = 0; i < mapTroopNodes.Count; i++)
                mapTroopNodes[i].image.rectTransform.localScale = mapTroopNodes[i].baseScale * iconScale;

            drawLine.enabled = CameraPlaneView.GetPlaneCorners(ref ground, camera.camera,
                MapRender.Instance.showLimitLength, ref corners);
            if (!drawLine.enabled) return;
            for (int i = 0; i < 4; i++)
                drawLine.line.dataPoints[i] = MiniMapProjection.Local(corners[i], projection.Size, grid);
            drawLine.line.dataPoints[4] = drawLine.line.dataPoints[0];
            drawLine.line.size = lineWidth / projection.Scale;
            drawLine.RefreshChart();
        }

        public void OnPointerDown(PointerEventData e)
        {
            if (viewport == null || projection.Scale <= 0 || e.button != PointerEventData.InputButton.Left ||
                e.pointerPressRaycast.gameObject != viewport.gameObject) return;
            pointer = e.pointerId;
            pressProjection = projection;
        }

        public void OnBeginDrag(PointerEventData e)
        {
            if (pointer == e.pointerId) e.eligibleForClick = false;
        }
        public void OnDrag(PointerEventData e) => Navigate(e);
        public void OnEndDrag(PointerEventData e)
        {
            if (pointer == e.pointerId) pointer = int.MinValue;
        }
        public void OnPointerClick(PointerEventData e)
        {
            Navigate(e);
            if (pointer == e.pointerId) pointer = int.MinValue;
        }

        void Navigate(PointerEventData e)
        {
            if (Input.touchCount > 1)
            {
                pointer = int.MinValue;
                return;
            }
            if (pointer != e.pointerId || !GameController.Instance.Enabled ||
                !GameController.Instance.DragMoveViewEnabled || GameSystemManager.Instance.CurrentCommand != null) return;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport.rectTransform, e.position, e.pressEventCamera, out var p)
                && pressProjection.TryWorld(p - viewport.rectTransform.rect.center, viewport.Diameter * .5f, out Vector3 world))
                MapRender.Instance.mapTopView.Focus(world);
        }
    }
}
