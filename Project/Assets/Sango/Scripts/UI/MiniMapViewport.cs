using Sango.Core;
using Sango.Render;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Sango.UI
{
    public partial class UIMiniMap : IPointerDownHandler, IPointerClickHandler, IDragHandler, IBeginDragHandler, IEndDragHandler
    {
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
        int pointer = int.MinValue;
        float range = 200f;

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
            if (plus != null) plus.gameObject.SetActive(false);
            if (minus != null) minus.gameObject.SetActive(false);
            if (scaleText != null) scaleText.gameObject.SetActive(false);
            var focus = viewport != null ? viewport.transform.Find("Focus") : null;
            if (focus != null) focus.gameObject.SetActive(false);
        }

        public void ZoomIn() { }
        public void ZoomOut() { }

        public void ResetNorth()
        {
            if (!GameController.Instance.Enabled || !GameController.Instance.RotateViewEnabled ||
                GameSystemManager.Instance.CurrentCommand != null) return;
            MapRender.Instance.mapTopView?.ResetNorth();
        }

        void ResetRadar(Scenario scenario)
        {
            mapBounds.sizeDelta = new Vector2(scenario.Map.Width, scenario.Map.Height);
            float grid = scenario.Map.GridSize;
            float maxRadius = 0f;
            scenario.citySet?.ForEach(city =>
            {
                if (city == null) return;
                float r = MiniMapProjection.Local(scenario.Map.Coords2Position(city.x, city.y), mapBounds.sizeDelta, grid).magnitude;
                if (r > maxRadius) maxRadius = r;
            });
            range = MiniMapProjection.FullMapRange(mapBounds.sizeDelta, mapEdgeCropCells, maxRadius);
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
            float diameter = viewport.Diameter;
            if (diameter <= 0 || (!dirty && diameter == lastDiameter)) return;
            lastDiameter = diameter;
            dirty = false;
            float grid = Scenario.Cur.Map.GridSize;
            Vector3 mapCenter = new Vector3(mapBounds.sizeDelta.y * .5f * grid, 0, mapBounds.sizeDelta.x * .5f * grid);
            projection = new MiniMapProjection(mapBounds.sizeDelta, grid, mapCenter, MapCamera.NorthYaw,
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
                node.image.enabled = node.city.IsCity() || showPorts;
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
