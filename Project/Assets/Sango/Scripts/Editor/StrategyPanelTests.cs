using NUnit.Framework;
using Sango.Core;
using Sango.Render;
using Sango.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.Tests.EditMode
{
    public class StrategyPanelTests
    {
        Scenario scenario, previous;
        MapRender render;
        UIGame game;
        StrategyMarkers markers;
        Camera camera;
        GameSystem previousFog;
        FogSystem fog;
        Force player;
        float width, height, alpha, border;
        Transform Panel => game.transform.Find("StrategyPanel");
        Transform Board => Panel.Find("Board");
        string Read(string name) => Board.Find(name).GetComponent<Text>().text;
        string Value(int index) => Panel.GetComponent<StrategyPanel>().stats[index].text;
        void Click(string name)
        {
            var item = Board.Find(name);
            if (item.TryGetComponent(out Toggle toggle)) toggle.isOn = !toggle.isOn;
            else item.GetComponent<Button>().onClick.Invoke();
        }
        void Refresh(float delta = 1) => markers.Refresh(render, scenario, delta);
        bool Tap(int x, int y) => render.mapTopView.TrySelectMarker(
            camera.WorldToScreenPoint(scenario.Map.Coords2Position(x, y)));

        StrategyTroopPortrait[] Portraits => markers.GetComponentsInChildren<StrategyTroopPortrait>();
        bool Tap(StrategyTroopPortrait portrait, bool badge = false)
        {
            var position = ((RectTransform)portrait.transform).anchoredPosition;
            if (badge) position += portrait.badge.anchoredPosition;
            return render.mapTopView.TrySelectMarker(position);
        }

        Troop Deploy(int id, Person leader, int x, Force force = null)
        {
            leader.BelongCorps = new Corps { BelongForce = force ?? player };
            leader.IsAlive = true;
            return scenario.Add(new Troop { Id = id, Leader = leader, IsAlive = true,
                troops = id * 100, cell = scenario.Map.GetCell(x, 6) });
        }

        [SetUp]
        public void SetUp()
        {
            previous = Scenario.Cur;
            width = Shader.GetGlobalFloat("_MapWidth");
            height = Shader.GetGlobalFloat("_MapHeight");
            alpha = Shader.GetGlobalFloat("_FactionMapAlpha");
            border = Shader.GetGlobalFloat("_FactionShowAreaBorder");
            scenario = new Scenario();
            var map = new Core.Map();
            map.Create(12, 12, 20);
            typeof(Scenario).GetProperty(nameof(Scenario.Map)).SetValue(scenario, map);
            typeof(Scenario).GetProperty(nameof(Scenario.Variables)).SetValue(scenario, new ScenarioVariables());
            typeof(Scenario).GetProperty(nameof(Scenario.Cur)).SetValue(null, scenario);
            player = scenario.Add(new Force { Id = 1, IsAlive = true, IsPlayer = true,
                mGovernor = new Person { Id = 1, IsAlive = true, Name = "刘备" } });

            var systems = GameSystemManager.Instance.systemMap;
            systems.TryGetValue(nameof(FogSystem), out previousFog);
            systems[nameof(FogSystem)] = fog = new FogSystem();

            var prefab = AssetDatabase.LoadAssetAtPath<UIGame>(
                "Assets/Mods/Content/Assets/UI/Prefab/window_game.prefab");
            game = UnityEngine.Object.Instantiate(prefab);
            var go = new GameObject("Markers", typeof(RectTransform));
            go.transform.SetParent(game.transform, false);
            markers = go.AddComponent<StrategyMarkers>();
            markers.Init(game);
            camera = new GameObject("Map camera").AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 165;
            camera.aspect = 16f / 9;
            camera.pixelRect = new Rect(0, 0, 1280, 720);
            camera.transform.SetPositionAndRotation(new Vector3(125, 300, 125), Quaternion.Euler(90, 0, 0));
            render = new MapRender();
            render.mapData = new MapData(render) { quadSize = 80 };
            render.mapData.Create(64, 64);
            render.mapCamera = new MapCamera(render) { camera = camera };
            render.mapStrategyMap = new MapStrategyMap(render);
            render.mapTopView = new MapTopView(render);
        }

        [TearDown]
        public void TearDown()
        {
            // EditMode 下测试直接销毁预制体，不会像运行时一样自动派发 OnDisable。
            if (markers != null) markers.Refresh(null, null, 0);
            render?.mapTopView?.Cancel();
            if (game != null) UnityEngine.Object.DestroyImmediate(game.gameObject);
            if (camera != null) UnityEngine.Object.DestroyImmediate(camera.gameObject);
            fog?.Clear();
            var systems = GameSystemManager.Instance.systemMap;
            if (previousFog == null) systems.Remove(nameof(FogSystem));
            else systems[nameof(FogSystem)] = previousFog;
            typeof(Scenario).GetProperty(nameof(Scenario.Cur)).SetValue(null, previous);
            Shader.SetGlobalFloat("_MapWidth", width);
            Shader.SetGlobalFloat("_MapHeight", height);
            Shader.SetGlobalFloat("_FactionMapAlpha", alpha);
            Shader.SetGlobalFloat("_FactionShowAreaBorder", border);
        }

        void Enter()
        {
            render.mapTopView.Restore(3000, 38);
            Refresh();
            Assert.IsTrue(Board.gameObject.activeInHierarchy);
        }

        [Test]
        public void ZoomOwnsThePanelAndPreservesTurnVisibility()
        {
            render.mapTopView.Restore(400, 38);
            Refresh();
            Assert.IsFalse(Panel.gameObject.activeSelf);
            Enter();
            var original = Panel;
            var list = game.uIPlayerInfoPanel.GetComponent<CanvasGroup>();
            Assert.IsFalse(list.blocksRaycasts);
            Assert.IsFalse(markers.GetComponent<CanvasGroup>().blocksRaycasts);
            Assert.IsTrue(Board.Find("Frame/bg").GetComponent<Image>().raycastTarget);
            Click("Collapse");
            Assert.IsFalse(Board.gameObject.activeSelf);
            Panel.Find("Expand").GetComponent<Button>().onClick.Invoke();
            Assert.IsTrue(Board.gameObject.activeSelf);
            Click("Diplomacy");
            Refresh();
            Assert.AreEqual(StrategyViewMode.Diplomacy, render.mapStrategyMap.viewMode);
            Assert.IsTrue(Board.Find("Relations").gameObject.activeSelf);
            Click("Borders");
            Assert.IsFalse(render.mapStrategyMap.showAreaBorder);
            render.mapStrategyMap.SetAreaBorderVisible(true);
            Refresh();
            Assert.IsTrue(Board.Find("Borders").GetComponent<Toggle>().isOn);
            list.gameObject.SetActive(false);
            render.mapTopView.Cancel();
            Refresh();
            Assert.IsFalse(Panel.gameObject.activeSelf);
            Assert.IsTrue(list.blocksRaycasts);
            Assert.IsFalse(list.gameObject.activeSelf);
            Enter();
            Assert.AreSame(original, Panel);
        }

        [Test]
        public void MainHudFadesAndReversesWithoutChangingRadarPreference()
        {
            var radar = game.miniMapObj;
            radar.SetActive(false);
            var main = game.transform.Find("down");
            var group = Panel.GetComponent<CanvasGroup>();
            var original = ((RectTransform)Panel).anchoredPosition;
            render.mapTopView.Restore(3000, 38);
            Refresh(.14f);
            var down = main.GetComponent<CanvasGroup>();
            Assert.That(down.alpha, Is.InRange(.001f, .999f));
            Assert.IsFalse(down.blocksRaycasts);
            float partial = group.alpha;
            Assert.That(partial, Is.InRange(.001f, .999f));
            Assert.Less(((RectTransform)Panel).anchoredPosition.x, original.x);
            render.mapTopView.Restore(400, 38);
            Refresh(.025f);
            Assert.Less(group.alpha, partial);
            Assert.Greater(group.alpha, 0);
            Enter();
            Assert.AreEqual(1, group.alpha);
            Assert.AreEqual(0, down.alpha);
            Assert.AreEqual(0, game.transform.Find("top").GetComponent<CanvasGroup>().alpha);
            Assert.AreEqual(original, ((RectTransform)Panel).anchoredPosition);
            render.mapTopView.Restore(400, 38);
            Refresh();
            Assert.AreEqual(1, down.alpha);
            Assert.IsTrue(down.blocksRaycasts);
            Assert.IsFalse(radar.activeSelf);
        }

        [Test]
        public void IndependentMessageWindowFollowsTheSwitch()
        {
            Enter();
            var messages = new GameObject("Messages", typeof(RectTransform), typeof(CanvasGroup));
            try
            {
                var group = messages.GetComponent<CanvasGroup>();
                group.alpha = .8f;
                group.interactable = false;
                var window = new Window.WindowInterface { ugui_instance = messages.AddComponent<UGUIWindow>() };
                GameEvent.OnWindowCreate?.Invoke("window_player_message", window);
                Assert.AreEqual(0, group.alpha);
                Assert.IsFalse(group.blocksRaycasts);
                markers.Refresh(null, null, 0);
                Assert.AreEqual(.8f, group.alpha);
                Assert.IsFalse(group.interactable);
                Assert.IsTrue(group.blocksRaycasts);
            }
            finally { UnityEngine.Object.DestroyImmediate(messages); }
        }

        [Test]
        public void FiltersClearSelectionAndPickingWithoutChangingTotals()
        {
            var corps = new Corps { BelongForce = player };
            scenario.Add(new City { Id = 1, IsAlive = true, Name = "襄阳", x = 3, y = 3,
                troops = 300, BelongCorps = corps, BuildingType = new BuildingType { kind = (int)BuildingKindType.City } });
            scenario.Add(new City { Id = 2, IsAlive = true, Name = "江陵港", x = 6, y = 6,
                troops = 200, BelongCorps = corps, BuildingType = new BuildingType { kind = (int)BuildingKindType.Port } });
            var troop = new Troop { Id = 1, IsAlive = true, troops = 150, morale = 80,
                Leader = new Person { IsAlive = true, Name = "关羽", BelongCorps = corps },
                cell = scenario.Map.GetCell(8, 8) };
            scenario.Add(troop);
            Enter();
            Assert.AreEqual("650", Value(3));
            Assert.IsTrue(Tap(3, 3));
            Refresh();
            Assert.AreEqual("襄阳", Read("Heading"));
            Assert.AreEqual("300", Value(0));
            Click("Cities");
            Refresh();
            Assert.IsFalse(Tap(3, 3));
            Assert.AreEqual("650", Value(3));
            Assert.IsTrue(Tap(6, 6));
            Refresh();
            Assert.AreEqual("港口", Read("Kind"));
            Click("Outposts");
            Refresh();
            Assert.IsFalse(Tap(6, 6));
            Assert.IsTrue(Tap(8, 8));
            Refresh();
            Assert.AreEqual("80", Value(1));
            troop.IsAlive = false;
            Refresh();
            Assert.IsFalse(Tap(8, 8));
            Assert.AreEqual("500", Value(3));
        }

        [Test]
        public void DenseTroopsShowTheirGovernorThenHighestOfficerAndKeepIndividualIntel()
        {
            camera.orthographicSize = 650;
            var lower = Deploy(1, new Person { Name = "张飞", Official = new Official { Id = 1, level = 5 } }, 5);
            var higher = Deploy(2, new Person { Name = "关羽", Official = new Official { Id = 3, level = 2 } }, 6);
            var ruler = Deploy(3, player.mGovernor, 7);
            Enter();
            Assert.AreEqual(1, Portraits.Length);
            var portrait = Portraits[0];
            Assert.AreEqual("3", portrait.number.text);
            Assert.AreEqual("3", Value(2));
            Assert.AreEqual("600", Value(3));
            Assert.IsTrue(Tap(portrait));
            Refresh();
            Assert.AreEqual("刘备", Read("Heading"));
            Assert.AreEqual("300", Value(0));
            Assert.IsTrue(Tap(portrait, true));
            Refresh();
            Assert.AreEqual("关羽", Read("Heading"));
            Assert.AreEqual("200", Value(0));
            Assert.IsTrue(Tap(portrait, true));
            Refresh();
            Assert.AreEqual("张飞", Read("Heading"));
            Assert.AreEqual("100", Value(0));
            Click("Troops");
            Refresh();
            Assert.AreEqual(0, Portraits.Length);
            Assert.IsFalse(Tap(6, 6));
            Assert.AreEqual("3", Value(2));
            ruler.IsAlive = false;
            Click("Troops");
            Refresh();
            Assert.AreSame(portrait, Portraits[0]);
            Assert.AreEqual("2", portrait.number.text);
            Assert.IsTrue(Tap(portrait));
            Refresh();
            Assert.AreEqual(higher.Leader.Name, Read("Heading"));
            camera.orthographicSize = 90;
            Refresh();
            Assert.AreEqual(2, Portraits.Length);
            foreach (var item in Portraits) Assert.IsFalse(item.badge.gameObject.activeSelf);
            Assert.IsTrue(Tap(5, 6));
            Refresh();
            Assert.AreEqual(lower.Leader.Name, Read("Heading"));
        }

        [Test]
        public void AColumnDoesNotMergeThroughIntermediateTroops()
        {
            camera.orthographicSize = 240;
            Deploy(1, player.mGovernor, 5);
            Deploy(2, new Person { Name = "张飞" }, 6);
            Deploy(3, new Person { Name = "关羽" }, 7);
            Enter();
            var items = Portraits;
            Assert.AreEqual(2, items.Length);
            // 中间部队可以归入较近的任意一端。只有一端应显示队数。
            var grouped = System.Array.FindAll(items, p => p.badge.gameObject.activeSelf);
            Assert.AreEqual(1, grouped.Length);
            Assert.AreEqual("2", grouped[0].number.text);
        }

        [Test]
        public void EqualRanksUseCommandAndAdjacentForcesStaySeparateNearACity()
        {
            camera.orthographicSize = 650;
            player.mFlag = new Flag { color = Color.green };
            var enemy = scenario.Add(new Force { Id = 2, IsAlive = true,
                mFlag = new Flag { color = Color.red },
                mGovernor = new Person { Id = 3, IsAlive = true, Name = "曹操" } });
            Deploy(1, new Person { Name = "简雍", command = { _value = 35 } }, 4);
            Deploy(2, new Person { Name = "赵云", command = { _value = 93 } }, 5);
            Deploy(3, enemy.mGovernor, 7, enemy);
            scenario.Add(new City { Id = 1, Name = "襄阳", IsAlive = true, x = 6, y = 6,
                BuildingType = new BuildingType { kind = (int)BuildingKindType.City } });
            Enter();
            var items = Portraits;
            Assert.AreEqual(2, items.Length);
            Assert.AreNotEqual(items[0].trim.color, items[1].trim.color);
            enemy.mFlag.color = player.mFlag.color;
            Refresh();
            Assert.AreEqual(2, Portraits.Length, "同色的不同势力也不能合并");
            foreach (var portrait in items)
            {
                Assert.IsTrue(portrait.line.enabled && portrait.pin.enabled);
                Assert.IsTrue(Tap(portrait));
                Refresh();
                Assert.AreEqual(portrait.badge.gameObject.activeSelf ? "赵云" : "曹操", Read("Heading"));
            }
            Assert.IsTrue(Tap(6, 6));
            Refresh();
            Assert.AreEqual("襄阳", Read("Heading"));
        }

        [Test]
        public void FogRemovesHiddenOfficersBeforeGroupingAndPicking()
        {
            scenario.Variables.fogOfWarEnabled = true;
            scenario.Variables.fogAllExplored = false;
            camera.orthographicSize = 650;
            var enemy = scenario.Add(new Force { Id = 2, IsAlive = true,
                mGovernor = new Person { Id = 2, IsAlive = true, Name = "曹操" } });
            Deploy(1, enemy.mGovernor, 5, enemy);
            Deploy(2, new Person { Name = "许褚" }, 6, enemy);
            fog.OnWorldReady(scenario);
            fog.State.AddVisible(5, 6);
            fog.State.AddVisible(6, 6);
            Enter();
            var portrait = Portraits[0];
            Assert.AreEqual("2", portrait.number.text);
            fog.State.RemoveVisible(5, 6);
            Assert.IsFalse(Tap(portrait));
            Refresh();
            Assert.IsFalse(portrait.badge.gameObject.activeSelf);
            Assert.IsTrue(Tap(portrait));
            Refresh();
            Assert.AreEqual("许褚", Read("Heading"));
            fog.State.RemoveVisible(6, 6);
            Refresh();
            Assert.AreEqual(0, Portraits.Length);
            Assert.AreEqual("我方军情", Read("Affiliation"));
        }

        [Test]
        public void FogRedactsAnExploredCityAndDropsAnUnseenTroop()
        {
            scenario.Variables.fogOfWarEnabled = true;
            scenario.Variables.fogAllExplored = false;
            scenario.Add(new City { Id = 1, Name = "许昌", IsAlive = true, x = 3, y = 3, troops = 950, gold = 320 });
            scenario.Add(new Troop { Id = 1, IsAlive = true, troops = 230, cell = scenario.Map.GetCell(8, 8) });
            fog.OnWorldReady(scenario);
            Enter();
            Assert.IsFalse(Tap(3, 3));
            fog.State.AddVisible(3, 3);
            Refresh();
            Assert.IsTrue(Tap(3, 3));
            Refresh();
            Assert.AreEqual("950", Value(0));
            fog.State.RemoveVisible(3, 3);
            Refresh();
            Assert.AreEqual("许昌", Read("Heading"));
            Assert.AreEqual("暂无视野", Read("Affiliation"));
            for (int i = 0; i < 4; i++) Assert.AreEqual(FogIntel.Unknown, Value(i));
            fog.State.AddVisible(8, 8);
            Refresh();
            Assert.IsTrue(Tap(8, 8));
            Refresh();
            Assert.AreEqual("230", Value(0));
            fog.State.RemoveVisible(8, 8);
            Refresh();
            Assert.AreEqual("我方军情", Read("Affiliation"));
            Assert.IsFalse(Tap(8, 8));
        }
    }
}
