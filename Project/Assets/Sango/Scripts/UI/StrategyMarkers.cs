using System.Collections.Generic;
using Sango.Core;
using Sango.Render;
using UnityEngine;
using UnityEngine.UI;
using Candidate = Sango.UI.StrategyTroopPortrait.Candidate;

namespace Sango.UI
{
    /// <summary>独立于小地图开关，标记不拦截拖动或双指，抬手时按屏幕距离拾取。</summary>
    public sealed class StrategyMarkers : MonoBehaviour
    {
        sealed class Marker
        {
            public Graphic graphic;
            public Vector2 screen;
            public Rect bounds;
            public City city;
        }

        readonly List<Marker> markers = new List<Marker>();
        readonly List<Candidate> candidates = new List<Candidate>();
        readonly List<StrategyTroopPortrait> portraits = new List<StrategyTroopPortrait>();
        int portraitCount;
        readonly List<Text> labels = new List<Text>();
        readonly List<Rect> occupied = new List<Rect>();
        int used, labelCount;
        Font font;
        CanvasGroup group;
        MapTopView controller;
        RectTransform root;
        Camera view;
        Text selected;
        RectTransform namePlate;
        StrategyPanel panel;
        Scenario boundScenario;
        SangoObject lastTarget;
        float lastTap;

        public void Init(UIGame owner)
        {
            font = owner.forceText.font;
            root = (RectTransform)transform;
            group = gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            panel = owner.GetComponentInChildren<StrategyPanel>(true);
            if (panel != null) panel.Init(owner, transform, FullMap, () => controller.ResetNorth(), ReturnToBattle);
            namePlate = Child(transform, "NamePlate", Vector2.zero);
            var background = namePlate.gameObject.AddComponent<Image>();
            background.sprite = panel?.portrait?.badge.GetComponent<Image>().sprite;
            background.type = Image.Type.Sliced;
            background.color = new Color(.23f, .29f, .27f, .95f);
            background.raycastTarget = false;
            selected = Label("Selection", 18);
            selected.transform.SetParent(namePlate, false);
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
            t.supportRichText = false;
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

        void AddCity(Vector3 world, Color color, City city)
        {
            if (!ScreenPoint(world, out var screen, out var p)) return;
            if (used == markers.Count)
            {
                var rect = Child(transform, "Marker", Vector2.one * 11);
                rect.localRotation = Quaternion.Euler(0,0,45);
                Graphic icon = rect.gameObject.AddComponent<Image>();
                icon.raycastTarget = false;
                rect.gameObject.AddComponent<Outline>().effectDistance = new Vector2(1,-1);
                markers.Add(new Marker { graphic = icon });
            }
            var m = markers[used++];
            m.city = city;
            m.screen = screen;
            m.graphic.enabled = true;
            m.graphic.color = color;
            var rt = m.graphic.rectTransform;
            rt.anchoredPosition = p;
            rt.sizeDelta = Vector2.one * (city.IsCity() ? 11 : 6);
            m.bounds = new Rect(p - Vector2.one * 7, Vector2.one * 14);
            if (city == lastTarget) ShowName(city.Name, p + Vector2.up * 22);
        }

        void ShowName(string name, Vector2 pos)
        {
            selected.text = name;
            var size = new Vector2(Mathf.Min(210, selected.preferredWidth) + 18, 25);
            namePlate.sizeDelta = size;
            namePlate.anchoredPosition = pos;
            occupied.Add(new Rect(pos - size * .5f, size));
            selectionOnScreen = true;
        }

        bool selectionOnScreen;

        void LateUpdate() => Refresh(MapRender.Instance, Scenario.Cur, Time.unscaledDeltaTime);

        public void Refresh(MapRender render, Scenario scenario, float delta)
        {
            if (controller != render?.mapTopView || boundScenario != scenario)
            {
                Unbind();
                boundScenario = scenario;
                controller = render?.mapTopView;
                if (controller != null) controller.TrySelectMarker = Select;
                if (panel != null) panel.ResetLayers();
            }
            bool ready = controller != null && render.mapStrategyMap != null &&
                render.mapCamera?.camera != null && scenario?.Map?.HexWorld != null;
            bool active = ready && controller.isActive;
            if (panel != null) panel.Transition(active, ready ? delta : float.MaxValue);
            if (!active) lastTarget = null;
            if (!ready || controller.Blend < .25f)
            {
                group.alpha = 0;
                used = 0;
                ClearTroops();
                return;
            }
            group.alpha = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.25f,.60f,controller.Blend));
            view = render.mapCamera.camera;
            selectionOnScreen = false;
            used = labelCount = 0;
            var map = scenario.Map;
            occupied.Clear();
            candidates.Clear();
            var layer = render.mapStrategyMap;
            var player = active ? MapStrategyMap.FindPlayer(scenario) : null;
            var totals = new StrategyPanel.Totals();
            bool found = false;
            // 汇总与标记复用一次遍历。统计在屏幕裁剪和图层开关之前进行。
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                var c = scenario.citySet[i];
                if (c == null || !c.IsAlive) continue;
                var visibility = FogIntel.GetCityVisibility(c);
                if (visibility < FogVisibility.Explored) continue;
                bool city = c.IsCity();
                if (active && (player == null || c.BelongForce == player))
                {
                    if (city) totals.cities++;
                    else totals.outposts++;
                    if (visibility >= FogVisibility.Visible) totals.soldiers += c.troops;
                }
                if (panel != null && !(city ? panel.Cities : panel.Outposts)) continue;
                if (lastTarget == c) found = true;
                Color color = visibility == FogVisibility.Explored ? StrategyPanel.UnknownColor :
                    layer.DisplayColor(c.BelongForce, out _);
                AddCity(map.Coords2Position(c.x,c.y),color,c);
            }
            for (int i = 0; i < scenario.troopsSet.Count; i++)
            {
                var t = scenario.troopsSet[i];
                if (t?.cell == null || !FogIntel.CanSeeTroop(t)) continue;
                var force = t.BelongForce;
                if (active && (player == null || force == player))
                {
                    totals.troops++;
                    totals.soldiers += t.troops;
                }
                if (panel == null || !panel.Troops) continue;
                if (lastTarget == t) found = true;
                if (ScreenPoint(map.Coords2Position(t.cell.x,t.cell.y), out _, out var position))
                    candidates.Add(new Candidate(t, force, position));
            }
            if (!found) lastTarget = null;
            for (int i = used; i < markers.Count; i++) markers[i].graphic.enabled = false;
            bool grouped = DrawTroops(layer);
            if (panel == null || panel.Names) DrawNames(layer, map);
            for (int i = labelCount; i < labels.Count; i++) labels[i].enabled = false;
            if (namePlate.gameObject.activeSelf != selectionOnScreen) namePlate.gameObject.SetActive(selectionOnScreen);
            if (selectionOnScreen && namePlate.GetSiblingIndex() != transform.childCount - 1)
                namePlate.SetAsLastSibling();
            if (active && panel != null) panel.Refresh(layer, player, totals, lastTarget, grouped);
        }

        void ClearTroops()
        {
            candidates.Clear();
            for (int i = 0; i < portraitCount; ++i) portraits[i].Hide();
            portraitCount = 0;
        }

        bool DrawTroops(MapStrategyMap layer)
        {
            if (candidates.Count == 0) { ClearTroops(); return false; }
            candidates.Sort();
            int previous = portraitCount;
            portraitCount = 0;
            // 只量到代表的距离，避免首尾相接的长阵在缩放时合并成一队。
            float range = panel.mergeDistance * panel.mergeDistance;
            foreach (var candidate in candidates)
            {
                StrategyTroopPortrait nearest = null;
                float best = range;
                for (int i = 0; i < portraitCount; i++)
                {
                    var rep = portraits[i].Representative;
                    if (candidate.force == null || candidate.force != rep.force) continue;
                    float distance = (candidate.position - rep.position).sqrMagnitude;
                    if (distance >= best) continue;
                    best = distance;
                    nearest = portraits[i];
                }
                if (nearest == null)
                {
                    if (portraitCount == portraits.Count) portraits.Add(Instantiate(panel.portrait, root, false));
                    nearest = portraits[portraitCount++];
                    nearest.members.Clear();
                }
                nearest.members.Add(candidate);
            }
            for (int i = portraitCount; i < previous; i++) portraits[i].Hide();

            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, view.pixelRect.min, Game.Instance.UICamera, out var min);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, view.pixelRect.max, Game.Instance.UICamera, out var max);
            var size = ((RectTransform)panel.portrait.transform).sizeDelta;
            bool grouped = false;
            Rect selectedBounds = default;
            for (int i = 0; i < portraitCount; i++)
            {
                var portrait = portraits[i];
                var rep = portrait.Representative;
                var bounds = Place(rep.position, size, min, max);
                int index = portrait.IndexOf(lastTarget);
                portrait.Draw(bounds, layer.DisplayColor(rep.force, out _), index);
                occupied.Add(new Rect(bounds.xMin, bounds.yMin - 5, bounds.width + 7, bounds.height + 5));
                if (index < 0) continue;
                grouped = portrait.members.Count > 1;
                selectedBounds = bounds;
            }
            if (selectedBounds.width > 0 && lastTarget is Troop troop)
            {
                float x = Mathf.Clamp(selectedBounds.center.x, min.x + 38, max.x - 38);
                float y = selectedBounds.yMax + 16;
                var area = new Rect(x - 38, y - 13, 76, 26);
                if (area.yMax > max.y || (selectedBounds.yMin > min.y + 34 && Overlaps(area)))
                    y = selectedBounds.yMin - 20;
                ShowName(troop.Name ?? troop.Leader?.Name ?? "部队", new Vector2(x, y));
            }
            return grouped;
        }

        static readonly Vector2[] Offsets =
        {
            Vector2.zero, Vector2.up, Vector2.right, Vector2.left, Vector2.down,
            new Vector2(1,1), new Vector2(-1,1), new Vector2(1,-1), new Vector2(-1,-1)
        };

        // 敌我相遇或围城时让头像错开，用短线指回实际位置。优先避让其它头像。
        Rect Place(Vector2 anchor, Vector2 size, Vector2 min, Vector2 max)
        {
            Rect best = default;
            int bestCost = int.MaxValue;
            foreach (var offset in Offsets)
            {
                var p = anchor - size * .5f + Vector2.Scale(offset, size + Vector2.one * 9);
                p.x = Mathf.Clamp(p.x, min.x + 3, max.x - size.x - 10);
                p.y = Mathf.Clamp(p.y, min.y + 7, max.y - size.y - 3);
                var area = new Rect(p.x - 2, p.y - 6, size.x + 9, size.y + 8);
                int cost = 0;
                for (int i = 0; i < occupied.Count; i++)
                    if (occupied[i].Overlaps(area)) cost += used + 1;
                for (int i = 0; i < used; i++)
                    if (area.Overlaps(markers[i].bounds)) cost++;
                if (cost >= bestCost) continue;
                best = new Rect(p, size);
                bestCost = cost;
                if (cost == 0) break;
            }
            return best;
        }

        bool Overlaps(Rect area)
        {
            for (int i = 0; i < occupied.Count; i++)
                if (occupied[i].Overlaps(area)) return true;
            return false;
        }

        void DrawNames(MapStrategyMap layer, Core.Map map)
        {
            var forces = layer.GetForceLabels();
            for (int i = 0; i < forces.Count; i++)
            {
                var f = forces[i];
                if (!FogIntel.IsForceKnown(f.force) || string.IsNullOrEmpty(f.force.Name)) continue;
                Vector3 center = new Vector3(f.normV * map.Height,0,f.normU * map.Width) * map.GridSize;
                Cell cell = map.GetCell(center);
                if (cell == null || FogIntel.GetCellVisibility(cell.x,cell.y) < FogVisibility.Explored) continue;
                if (!ScreenPoint(center, out _, out var p)) continue;
                int size = Mathf.RoundToInt(Mathf.Lerp(16,25,Mathf.Clamp01(f.cellCount/1800f)));
                float width = size * f.force.Name.Length + 8;
                Rect area = new Rect(p.x - width * .5f, p.y + 6, width, size + 4);
                if (Overlaps(area)) continue;
                occupied.Add(area);
                if (labelCount == labels.Count) labels.Add(Label("Force", size));
                var label = labels[labelCount++];
                label.enabled = true;
                label.fontSize = size;
                label.text = f.force.Name;
                label.rectTransform.anchoredPosition = p + Vector2.up * 16;
            }
        }

        bool Select(Vector2 screen)
        {
            if (panel != null && panel.Troops &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, Game.Instance.UICamera, out var point))
            {
                for (int i = portraitCount - 1; i >= 0; i--)
                    if (portraits[i].Hit(point, lastTarget, out var troop, out var cycle))
                        return Pick(troop, cycle);
            }
            Marker best = null;
            float radius = Mathf.Max(14, Mathf.Min(Screen.width,Screen.height)*.021f);
            float distance = radius * radius;
            for (int i = 0; i < used; i++)
            {
                var m = markers[i];
                float d = (screen - m.screen).sqrMagnitude;
                if (d > distance) continue;
                if (m.city != null && (!m.city.IsAlive || !FogIntel.CanSeeBuilding(m.city))) continue;
                best = m;
                distance = d;
            }
            if (best == null)
            {
                lastTarget = null;
                return false;
            }
            return Pick(best.city, false);
        }

        bool Pick(SangoObject target, bool cycle)
        {
            if (!cycle && lastTarget == target && Time.unscaledTime - lastTap < .4f)
                ReturnToBattle();
            lastTarget = target;
            lastTap = cycle ? float.NegativeInfinity : Time.unscaledTime;
            return true;
        }

        void FullMap()
        {
            lastTarget = null;
            controller.Enter();
        }

        void ReturnToBattle()
        {
            // 按下到抬手之间目标可能已经移动、退场或进入迷雾。
            var map = Scenario.Cur?.Map;
            if (map?.HexWorld == null || boundScenario != Scenario.Cur) return;
            if (lastTarget is City c && c.IsAlive && FogIntel.CanSeeBuilding(c))
                controller.Focus(map.Coords2Position(c.x, c.y), true);
            else if (lastTarget is Troop t && t.cell != null && FogIntel.CanSeeTroop(t))
                controller.Focus(map.Coords2Position(t.cell.x, t.cell.y), true);
            else if (lastTarget == null) controller.Exit();
        }

        void Unbind()
        {
            if (controller != null) controller.TrySelectMarker = null;
            if (panel != null) panel.Restore();
            boundScenario = null;
            controller = null;
            used = 0;
            ClearTroops();
            lastTarget = null;
        }

        void OnDisable() => Unbind();
    }
}
