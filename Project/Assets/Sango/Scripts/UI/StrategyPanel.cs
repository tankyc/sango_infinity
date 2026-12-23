using System.Collections.Generic;
using Sango.Core;
using Sango.Render;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Sango.UI
{
    /// <summary>window_game 中独立的战略界面，标记层负责镜头与情报来源。</summary>
    [RequireComponent(typeof(CanvasGroup))]
    public sealed class StrategyPanel : MonoBehaviour
    {
        internal struct Totals
        {
            public int cities, outposts, troops;
            public long soldiers;
        }

        internal static readonly Color32 UnknownColor = new Color32(142, 145, 145, 255);

        [Header("界面切换")]
        [Min(.01f)] public float transitionSeconds = .32f;
        public float slideDistance = 100;
        public GameObject board;
        public Button expand, collapse, fullMap, north, returnButton;
        public Text date, returnLabel;
        [Header("图层与图例")]
        public Toggle faction, diplomacy, cities, outposts, troops, names, borders;
        public Text legend;
        public GameObject relations;
        public Image[] relationKeys;
        [Header("军情")]
        public Text heading, kind, affiliation;
        public Image flag;
        public UITextField[] stats;
        [Header("部队标记")]
        public StrategyTroopPortrait portrait;
        public Text help;
        [Min(1)] public float mergeDistance = 46;

        internal bool Cities => cities.isOn;
        internal bool Outposts => outposts.isOn;
        internal bool Troops => troops.isOn;
        internal bool Names => names.isOn;

        readonly long?[] numbers = new long?[4];
        MapStrategyMap layer;
        UIGame game;
        Transform markers;
        RectTransform root;
        Vector2 origin;
        CanvasGroup group;
        float progress;

        internal void Init(UIGame owner, Transform markerLayer, UnityAction fit, UnityAction resetNorth, UnityAction back)
        {
            game = owner;
            markers = markerLayer;
            root = (RectTransform)transform;
            origin = root.anchoredPosition;
            group = GetComponent<CanvasGroup>();
            collapse.onClick.AddListener(() => Collapse(true));
            expand.onClick.AddListener(() => Collapse(false));
            fullMap.onClick.AddListener(fit);
            north.onClick.AddListener(resetNorth);
            returnButton.onClick.AddListener(back);
            faction.onValueChanged.AddListener(on => { if (on) layer?.SetViewMode(StrategyViewMode.Faction); });
            diplomacy.onValueChanged.AddListener(on => { if (on) layer?.SetViewMode(StrategyViewMode.Diplomacy); });
            borders.onValueChanged.AddListener(on => layer?.SetAreaBorderVisible(on));
            for (int i = 0; i < relationKeys.Length; ++i)
                relationKeys[i].color = MapStrategyMap.RelationColor((byte)((i + 1) % 5));
            gameObject.SetActive(false);
        }

        internal void ResetLayers()
        {
            cities.SetIsOnWithoutNotify(true);
            outposts.SetIsOnWithoutNotify(true);
            troops.SetIsOnWithoutNotify(true);
            names.SetIsOnWithoutNotify(true);
        }

        void Collapse(bool folded)
        {
            board.SetActive(!folded);
            expand.gameObject.SetActive(folded);
        }

        // 保留每个战术控件的 activeSelf，战报收起、雷达开关和回合引起的显示变化仍由原系统处理。
        static readonly string[] ExtraWindows = { "window_player_message", "window_mobile_cancel", "window_object_pop_info" };
        readonly Dictionary<CanvasGroup, (float alpha, bool input, bool raycasts)> tactical =
            new Dictionary<CanvasGroup, (float, bool, bool)>();

        void Track(GameObject target)
        {
            if (!target.TryGetComponent(out CanvasGroup g)) g = target.AddComponent<CanvasGroup>();
            if (!tactical.ContainsKey(g)) tactical.Add(g, (g.alpha, g.interactable, g.blocksRaycasts));
            g.interactable = g.blocksRaycasts = false;
            g.alpha = tactical[g].alpha * MainAlpha;
        }

        void TrackWindow(string windowName, Window.WindowInterface window)
        {
            if (window?.ugui_instance == null) return;
            foreach (string name in ExtraWindows)
                if (name == windowName) { Track(window.ugui_instance.gameObject); return; }
        }

        void Begin()
        {
            foreach (Transform child in game.transform)
                if (child != transform && child != markers) Track(child.gameObject);
            foreach (string name in ExtraWindows) TrackWindow(name, Window.Instance.GetWindow(name));
            GameEvent.OnWindowCreate += TrackWindow;
            game.cellInfoLabel.text = "";
            gameObject.SetActive(true);
            Collapse(false);
        }

        // 进出共用一个进度值，反向缩放时从当前帧折返。
        float MainAlpha => 1 - Mathf.SmoothStep(0, 1, progress / .6f);

        internal void Transition(bool active, float delta)
        {
            if (active && !gameObject.activeSelf) Begin();
            if (!gameObject.activeSelf) return;
            progress = Mathf.MoveTowards(progress, active ? 1 : 0, delta / Mathf.Max(.01f, transitionSeconds));
            if (!active && progress <= 0) { Restore(); return; }

            float main = MainAlpha;
            foreach (var pair in tactical)
                if (pair.Key != null) pair.Key.alpha = pair.Value.alpha * main;
            float fade = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.24f, 1, progress));
            group.alpha = fade;
            root.anchoredPosition = origin + Vector2.left * ((1 - fade) * slideDistance);
            group.blocksRaycasts = active && fade > .5f;
            group.interactable = group.blocksRaycasts && GameSystemManager.Instance.CurrentCommand == null;
        }

        internal void Restore()
        {
            RestoreMain();
            gameObject.SetActive(false);
        }

        void OnDisable()
        {
            if (tactical.Count > 0) RestoreMain();
        }

        void RestoreMain()
        {
            GameEvent.OnWindowCreate -= TrackWindow;
            foreach (var pair in tactical)
            {
                if (pair.Key == null) continue;
                pair.Key.alpha = pair.Value.alpha;
                pair.Key.interactable = pair.Value.input;
                pair.Key.blocksRaycasts = pair.Value.raycasts;
            }
            tactical.Clear();
            progress = 0;
            layer = null;
            root.anchoredPosition = origin;
        }

        internal void Refresh(MapStrategyMap map, Force player, Totals totals, SangoObject target, bool grouped)
        {
            layer = map;
            if (!board.activeSelf) return;
            date.text = game.dateText.text;
            bool diplomatic = map.viewMode == StrategyViewMode.Diplomacy;
            faction.SetIsOnWithoutNotify(!diplomatic);
            diplomacy.SetIsOnWithoutNotify(diplomatic);
            borders.SetIsOnWithoutNotify(map.showAreaBorder);
            bool showRelations = diplomatic && player != null;
            relations.SetActive(showRelations);
            legend.enabled = !showRelations;
            legend.text = diplomatic ? "无玩家，沿用势力旗色" : "各势力按旗色显示，白色为无主";

            returnLabel.text = target == null ? "返回战场" : "前往此处";
            help.text = grouped ? "点数字换队　双击头像前往" : "单击查军情　双击入战场";
            if (target is City city)
            {
                bool known = FogIntel.CanSeeCityDetail(city);
                heading.text = city.Name;
                kind.text = city.IsCity() ? "城池" : city.IsPort() ? "港口" : city.IsGate() ? "关隘" : "据点";
                affiliation.text = known ? city.BelongForce?.Name ?? "无主" : "暂无视野";
                flag.color = known ? map.DisplayColor(city.BelongForce, out _) : UnknownColor;
                Stat(0, "驻军", known ? city.troops : (long?)null);
                Stat(1, "耐久", known ? city.durability : (long?)null);
                Stat(2, "金钱", known ? city.gold : (long?)null);
                Stat(3, "兵粮", known ? city.food : (long?)null);
            }
            else if (target is Troop troop)
            {
                heading.text = troop.Name ?? troop.Leader?.Name ?? "部队";
                kind.text = "部队";
                affiliation.text = troop.BelongForce?.Name ?? "无主";
                flag.color = map.DisplayColor(troop.BelongForce, out _);
                Stat(0, "兵力", troop.troops);
                Stat(1, "气力", troop.morale);
                Stat(2, "金钱", troop.gold);
                Stat(3, "兵粮", troop.food);
            }
            else
            {
                heading.text = player?.Name ?? "天下概览";
                kind.text = "";
                affiliation.text = player == null ? "已知军情" : "我方军情";
                flag.color = map.DisplayColor(player, out _);
                Stat(0, "城池", totals.cities);
                Stat(1, "港关", totals.outposts);
                Stat(2, "部队", totals.troops);
                Stat(3, "兵力", totals.soldiers);
            }
        }

        void Stat(int index, string key, long? number)
        {
            stats[index].SetTitle(key);
            if (number == numbers[index] && stats[index].text.Length != 0) return;
            numbers[index] = number;
            stats[index].text = number?.ToString("N0") ?? FogIntel.Unknown;
        }
    }
}
