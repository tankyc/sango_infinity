using System.Collections.Generic;
using Sango.Core;
using Sango.Render;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    /// <summary>独立于小地图开关，标记不拦截拖动或双指，抬手时按屏幕距离拾取。</summary>
    public sealed class StrategyMarkers : MonoBehaviour
    {
        sealed class Marker
        {
            public Graphic graphic;
            public Vector2 screen;
            public Vector3 world;
            public City city;
            public Troop troop;
        }

        readonly List<Marker> markers = new List<Marker>();
        readonly List<Text> labels = new List<Text>();
        readonly List<Rect> occupied = new List<Rect>();
        int used, labelCount;
        Font font;
        CanvasGroup group;
        MapTopView controller;
        RectTransform root;
        Camera view;
        Text selected;
        object lastTarget;
        float lastTap;

        public void Init(Font labelFont)
        {
            font = labelFont;
            root = (RectTransform)transform;
            group = gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            selected = Label("Selection", 18);
        }

        internal static RectTransform Child(Transform parent, string name, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
            go.layer = parent.gameObject.layer;
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = size;
            return rect;
        }

        Text Label(string name, int size)
        {
            var t = Child(transform, name, new Vector2(210,42)).gameObject.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.alignment = TextAnchor.MiddleCenter;
            t.color = new Color(1,.94f,.74f);
            t.raycastTarget = false;
            t.gameObject.AddComponent<Outline>().effectDistance = new Vector2(1,-1);
            return t;
        }

        bool ScreenPoint(Vector3 world, out Vector2 screen, out Vector2 local)
        {
            Vector3 p = view.WorldToScreenPoint(world);
            screen = p;
            local = default;
            return p.z > 0 && view.pixelRect.Contains(screen) &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, Game.Instance.UICamera, out local);
        }

        void Add(Vector3 world, Force force, City city, Troop troop)
        {
            if (!ScreenPoint(world, out var screen, out var p)) return;
            if (used == markers.Count)
            {
                var rect = Child(transform, "Marker", Vector2.one * 11);
                Graphic icon = rect.gameObject.AddComponent<Image>();
                icon.raycastTarget = false;
                rect.gameObject.AddComponent<Outline>().effectDistance = new Vector2(1,-1);
                markers.Add(new Marker { graphic = icon });
            }
            var m = markers[used++];
            m.city = city;
            m.troop = troop;
            m.screen = screen;
            m.world = world;
            m.graphic.enabled = true;
            m.graphic.color = force == null ? Color.white : force.mFlag.color;
            var rt = m.graphic.rectTransform;
            rt.anchoredPosition = p;
            rt.sizeDelta = troop != null ? new Vector2(6, 9) : Vector2.one * (city.IsCity() ? 11 : 6);
            rt.localRotation = troop == null ? Quaternion.Euler(0,0,45) : Quaternion.identity;
            if (lastTarget != null && ((object)city == lastTarget || (object)troop == lastTarget))
            {
                if (Time.unscaledTime - lastTap > 3) return;
                selected.enabled = true;
                selected.text = city != null ? city.Name : troop.Name;
                selected.rectTransform.anchoredPosition = p + Vector2.up * 21;
                selected.transform.SetAsLastSibling();
            }
        }

        void LateUpdate()
        {
            var render = MapRender.Instance;
            var scenario = Scenario.Cur;
            if (controller != render?.mapTopView)
            {
                Unbind();
                controller = render?.mapTopView;
                if (controller != null) controller.TrySelectMarker = Select;
            }
            if (controller == null || controller.Blend < .25f || scenario?.Map?.HexWorld == null)
            {
                group.alpha = 0;
                used = 0;
                lastTarget = null;
                return;
            }
            group.alpha = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.25f,.60f,controller.Blend));
            view = render.mapCamera.camera;
            selected.enabled = false;
            used = labelCount = 0;
            var map = scenario.Map;
            occupied.Clear();
            var forces = render.mapStrategyMap.GetForceLabels();
            for (int i = 0; i < forces.Count; i++)
            {
                var f = forces[i];
                Vector3 center = new Vector3(f.normV * map.Height,0,f.normU * map.Width) * map.GridSize;
                Cell cell = map.GetCell(center);
                if (cell == null || FogIntel.GetCellVisibility(cell.x,cell.y) < FogVisibility.Explored) continue;
                if (!ScreenPoint(center, out _, out var p)) continue;
                int size = Mathf.RoundToInt(Mathf.Lerp(16,25,Mathf.Clamp01(f.cellCount/1800f)));
                float width = size * f.force.Name.Length + 8;
                Rect area = new Rect(p.x - width * .5f, p.y + 6, width, size + 4);
                bool overlaps = false;
                for (int j = 0; j < occupied.Count; j++)
                    if (occupied[j].Overlaps(area)) { overlaps = true; break; }
                if (overlaps) continue;
                occupied.Add(area);
                if (labelCount == labels.Count) labels.Add(Label("Force", size));
                var label = labels[labelCount++];
                label.enabled = true;
                label.fontSize = size;
                label.text = f.force.Name;
                label.rectTransform.anchoredPosition = p + Vector2.up * 16;
            }
            for (int i = labelCount; i < labels.Count; i++) labels[i].enabled = false;
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                var c = scenario.citySet[i];
                if (c == null || !c.IsAlive || FogIntel.GetCityVisibility(c) < FogVisibility.Explored) continue;
                Add(map.Coords2Position(c.x,c.y),c.BelongForce,c,null);
            }
            for (int i = 0; i < scenario.troopsSet.Count; i++)
            {
                var t = scenario.troopsSet[i];
                if (t?.cell == null || !t.IsAlive || !FogIntel.CanSeeTroop(t)) continue;
                Add(map.Coords2Position(t.cell.x,t.cell.y),t.BelongForce,null,t);
            }
            for (int i = used; i < markers.Count; i++) markers[i].graphic.enabled = false;
        }

        bool Select(Vector2 screen)
        {
            Marker best = null;
            float radius = Mathf.Max(14, Mathf.Min(Screen.width,Screen.height)*.021f);
            float distance = radius * radius;
            for (int i = 0; i < used; i++)
            {
                var m = markers[i];
                float d = (screen - m.screen).sqrMagnitude;
                if (d > distance) continue;
                if (m.city != null && FogIntel.GetCityVisibility(m.city) < FogVisibility.Explored) continue;
                if (m.troop != null && !FogIntel.CanSeeTroop(m.troop)) continue;
                best = m;
                distance = d;
            }
            if (best == null) return false;
            object target = (object)best.city ?? best.troop;
            if (lastTarget == target && Time.unscaledTime - lastTap < .4f)
                controller.Focus(best.world, true);
            lastTarget = target;
            lastTap = Time.unscaledTime;
            return true;
        }

        void Unbind()
        {
            if (controller != null) controller.TrySelectMarker = null;
            controller = null;
            lastTarget = null;
        }

        void OnDisable() => Unbind();
    }
}
