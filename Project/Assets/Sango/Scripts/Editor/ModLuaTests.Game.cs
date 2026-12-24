using System;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.Event;
using Sango.Core.Tools;
using Sango.UI;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Sango.Tests.EditMode
{
    public sealed partial class ModLuaTests
    {
        [Test]
        public void EveryGameEventHasAnAdapterAndUnloadsCleanly()
        {
            InitEditor();
            var fields = typeof(GameEvent).GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                .Where(x => typeof(Delegate).IsAssignableFrom(x.FieldType)).ToArray();
            var original = fields.Select(x => x.GetValue(null)).ToArray();
            Assert.GreaterOrEqual(fields.Length, 229);
            string script = string.Join("\n", fields.Select(x =>
                $"assert(GameEvent.{x.Name}(function() end))"));
            lua.LoadMods(new[] { Create("all_signals", script) });
            for (int i = 0; i < fields.Length; i++)
                Assert.AreNotEqual(original[i], fields[i].GetValue(null), fields[i].Name);
            lua.UnloadMods();
            for (int i = 0; i < fields.Length; i++)
                Assert.AreEqual(original[i], fields[i].GetValue(null), fields[i].Name);
        }

        [Test]
        public void OverridesChainIncludingBooleansStringsAndAllThreeResearchCosts()
        {
            InitEditor();
            var a = Create("first", @"
                assert(not mod.on('OnNotReal', function() end))
                assert(GameEvent.OnCityCalculateMaxGold(function(id, n)
                    assert(id == 37 and type(n) == 'number')
                    return n + 5
                end))
                assert(mod.on('OnPersonCheckBattleDeath', function(id, source, old) return not old end))
                assert(mod.on('OnGetAttributeName', function(level) return 'Rank' .. level end))
                assert(GameEvent.OnCityResearchCost(function(id, people, tech, gold, tp, turns)
                    assert(id == 37 and mod.numbers(people)[2] == 12 and tech == 15)
                    return {gold + 20, tp - 1, turns * 2}
                end))");
            var b = Create("second", @"
                local nextToken
                assert(mod.once('OnCityCalculateMaxGold', function(_, value)
                    assert(mod.off(nextToken))
                    assert(not mod.off(nextToken))
                    return value * 2
                end))
                nextToken = assert(mod.on('OnCityCalculateMaxGold', function() return -1 end))");
            lua.LoadMods(new[] { a, b });
            var city = new City { Id = 37 };
            var max = new OverrideData<int>(8);
            GameEvent.OnCityCalculateMaxGold.Invoke(city, max);
            Assert.AreEqual(26, max.Value);
            GameEvent.OnCityCalculateMaxGold.Invoke(city, max);
            Assert.AreEqual(31, max.Value);
            var death = new OverrideData<bool>(true);
            GameEvent.OnPersonCheckBattleDeath.Invoke(new Person(), null, death);
            Assert.IsFalse(death.Value);
            StringAssert.StartsWith("Rank17", GameEvent.OnGetAttributeName(17));
            var tp = new OverrideData<int>(80);
            var cost = new OverrideData<int>(100);
            var turns = new OverrideData<int>(4);
            GameEvent.OnCityResearchCost.Invoke(city, new[] { new Person(), new Person { Id = 12 } },
                new Technique { Id = 15 }, cost, tp, turns);
            CollectionAssert.AreEqual(new[] { 79, 120, 8 }, new[] { tp.Value, cost.Value, turns.Value });
        }

        [Test]
        public void BrokenLoadAndEventDoNotLeakOrBlockOtherMods()
        {
            InitEditor();
            var original = GameEvent.OnGetAbilityName;
            LogAssert.Expect(LogType.Warning, new Regex("bad_init/Lua/Main.lua"));
            LogAssert.Expect(LogType.Warning, new Regex("bad_load/Lua/Main.lua"));
            lua.LoadMods(new[] {
                Create("bad_init", "GameEvent.OnGetAbilityName(function() return 'leaked' end) error('bad')"),
                Create("bad_load", "return {onLoad=function() GameEvent.OnGetAbilityName(function() end) error('bad') end}")
            });
            Assert.AreEqual(original, GameEvent.OnGetAbilityName);
            var bad = Create("error_event", "GameEvent.OnGetAbilityName(function() error('oops') end)");
            var good = Create("ok_event", "GameEvent.OnGetAbilityName(function() return 'OK' end)");
            lua.LoadMods(new[] { bad, good });
            LogAssert.Expect(LogType.Warning, new Regex("error_event/OnGetAbilityName"));
            Assert.AreEqual("OK", GameEvent.OnGetAbilityName(10));
            lua.UnloadMods();
            Assert.AreEqual(original, GameEvent.OnGetAbilityName);
        }

        [Test]
        public void ScenarioBaselineUsesOnlyCurrentModListeners()
        {
            InitEditor();
            var field = typeof(GameEventBaseline).GetField("baseline", BindingFlags.Static | BindingFlags.NonPublic);
            object old = field.GetValue(null);
            var original = GameEvent.OnGetAbilityName;
            try
            {
                lua.LoadMods(new[] { Create("was", "GameEvent.OnGetAbilityName(function() return 'old' end)") });
                GameEventBaseline.Capture();
                lua.UnloadMods();
                lua.LoadMods(new[] { Create("now", "GameEvent.OnGetAttributeName(function() return 'new' end)") });
                GameEventBaseline.Restore();
                Assert.AreEqual(original, GameEvent.OnGetAbilityName);
                Assert.AreEqual("new", GameEvent.OnGetAttributeName(99));
                lua.UnloadMods();
                GameEventBaseline.Restore();
                Assert.AreEqual(original, GameEvent.OnGetAbilityName);
            }
            finally { field.SetValue(null, old); }
        }

        [UnityTest]
        public System.Collections.IEnumerator CityReliefDemoAddsMenuAndAppliesOnlyToCurrentPlayersCity()
        {
            yield return new EnterPlayMode();
            var runtime = Game.Instance.Lua;
            runtime.Init();
            bool registered, available, disabled;
            int remaining, after, finalFood, finalSecurity;
            string message;
            var current = typeof(Scenario).GetProperty("Cur");
            var previous = Scenario.Cur;
            var scenario = new Scenario();
            var force = new Force { Id = 9, IsPlayer = true };
            typeof(Scenario).GetProperty("CurRunForce").SetValue(scenario, force);
            var city = new City
            {
                Id = 3, Name = "洛阳", BelongCorps = new Corps { BelongForce = force },
                foodLimit = 2000, food = 800, security = 98
            };
            scenario.Add(city);
            try
            {
                current.SetValue(null, scenario);
                var mod = ReadMod(System.IO.Path.GetFullPath("../Data/JSON-UI/LuaCityRelief"));
                runtime.LoadMods(new[] { mod });
                var menu = new ContextMenuData();
                GameEvent.OnCityContextMenuShow.Invoke(menu, city);
                registered = menu.headList.Exists(x => x.title == "开仓安民" && x.action != null);
                var window = Build(mod, "window_mod_city_relief");
                try
                {
                    var widgets = window.GetComponentsInChildren<JsonWidget>(true);
                    var button = Array.Find(widgets, x => x.name == "Apply").GetComponent<Button>();
                    available = button.interactable;
                    button.onClick.Invoke();
                    remaining = city.food;
                    after = city.security;
                    disabled = !button.interactable;
                    message = Array.Find(widgets, x => x.name == "Hint").caption.text;
                    city.security = 50;
                    city.BelongCorps = new Corps { BelongForce = new Force { Id = 10 } };
                    button.onClick.Invoke();
                    finalFood = city.food;
                    finalSecurity = city.security;
                }
                finally
                {
                    window.Close();
                    UnityEngine.Object.Destroy(window.gameObject);
                }
            }
            finally
            {
                current.SetValue(null, previous);
                runtime.Dispose();
            }
            yield return new ExitPlayMode();
            Assert.IsTrue(registered && available && disabled);
            Assert.AreEqual(600, remaining);
            Assert.AreEqual(100, after);
            StringAssert.Contains("提升 2 点", message);
            Assert.AreEqual(600, finalFood);
            Assert.AreEqual(50, finalSecurity);
        }

        [Test]
        public void ModSaveKeysAreIsolatedAcrossModsAndSurviveSerialization()
        {
            InitEditor();
            var current = typeof(Scenario).GetProperty("Cur");
            var previous = Scenario.Cur;
            var systems = GameSystemManager.Instance.systemMap;
            const string key = nameof(ScenarioEventManager);
            bool hadManager = systems.TryGetValue(key, out var old);
            try
            {
                systems[key] = new ScenarioEventManager();
                var scenario = new Scenario();
                current.SetValue(null, scenario);
                var first = Create("writer_a", "assert(mod.data.saved('visits', 21) == 21)");
                var second = Create("writer_b", "assert(mod.data.saved('visits', 42) == 42)");
                lua.LoadMods(new[] { first, second });
                string json = Newtonsoft.Json.JsonConvert.SerializeObject(scenario.EventStates);
                lua.UnloadMods();
                var restored = new Scenario
                {
                    EventStates = Newtonsoft.Json.JsonConvert.DeserializeObject<System.Collections.Generic.List<EventRunState>>(json)
                };
                current.SetValue(null, restored);
                var reader = Create("writer_a", "GameEvent.OnGetAbilityName(function() return 'v' .. mod.data.saved('visits') end)");
                lua.LoadMods(new[] { reader });
                StringAssert.StartsWith("v21", GameEvent.OnGetAbilityName(0));
                current.SetValue(null, new Scenario());
                StringAssert.StartsWith("v0", GameEvent.OnGetAbilityName(0));
            }
            finally
            {
                if (hadManager) systems[key] = old;
                else systems.Remove(key);
                current.SetValue(null, previous);
            }
        }

        [Test]
        public void NativeLimitCalculationRunsLuaOnMainThreadOnly()
        {
            InitEditor();
            var city = new City { Id = 9, goldLimit = 200 };
            var mod = Create("limit", @"
                assert(GameEvent.OnCityCalculateMaxGold(function(id, bonus)
                    return bonus + 30
                end))
                assert(GameEvent.OnCityCalculateWorkSpeed(function(id, job, people, value, preview, speed)
                    return speed * 2
                end))");
            lua.LoadMods(new[] { mod });
            city.CalculateLimit();
            Assert.AreEqual(230, city.GoldLimit);
            Assert.AreEqual(40, CityWorkSystem.ApplyWorkSpeed(city, 1, Array.Empty<Person>(), 20));
            var value = new OverrideData<int>(0);
            System.Threading.Tasks.Task.Run(() => GameEvent.OnCityCalculateMaxGold.Invoke(city, value)).Wait();
            Assert.AreEqual(0, value.Value);
        }

        [Test]
        public void CityTurnAndUiCanEditCurrentScenarioWithValidatedDataAndEffects()
        {
            InitEditor();
            var current = typeof(Scenario).GetProperty("Cur");
            var previous = Scenario.Cur;
            var scenario = new Scenario { Id = 9 };
            typeof(Scenario).GetProperty("Variables").SetValue(scenario, new ScenarioVariables());
            typeof(Scenario).GetProperty("CommonData").SetValue(scenario, new ScenarioCommonData());
            var city = new City { Id = 22, gold = 5, goldLimit = 120, storeLimit = 20 };
            var person = new Person { Id = 4 };
            scenario.Add(city);
            scenario.Add(person);
            scenario.Add(new Force { Id = 3 });
            scenario.Add(new Force { Id = 6 });
            scenario.CommonData.ItemTypes.Add(new ItemType { Id = 99, storeKind = 7 });
            var mod = Create("game_data", @"
                local d = mod.data
                local fields = assert(d.fields('city'))
                assert(fields.gold and fields.id == false)
                assert(d.get('city', 999, 'gold') == nil)
                assert(not d.set('city', 22, 'id', 3))
                assert(not d.set('city', 22, 'gold', 1.25))
                assert(not d.set('city', 22, 'gold', 0/0))
                assert(d.ids('city')[1] == 22 and #d.ids('city') == 1)
                assert(GameEvent.OnCityTurnStart(function(id, scenario)
                    assert(id == 22 and scenario == 9)
                    assert(d.add('city', id, 'gold', 2147483647) == 120)
                    assert(d.add('city', id, 'gold', -200) == 0)
                    assert(mod.effect('CityAddGold', {CitySlot=mod.ref('city',id), Value=40}))
                    assert(d.set('person', 4, 'command', 78) == 78)
                    assert(d.set('person', 4, 'loyalty', 999) == 255)
                    assert(d.set('rules', 1, 'fireSpreadEnabled', false) == false)
                    assert(d.set('rules', 1, 'foodFactor', 0.5) == 0.5)
                    assert(d.set('rules', 1, 'seekOfficeChanceDivisor', 0) == 1)
                    assert(d.item('city', id, 99, 50) == 20)
                    assert(d.item('city', id, 99, -6, true) == 14)
                    assert(d.relation(3, 6, 91) == 91)
                    assert(d.relation(6, 3, 15, true) == 100)
                    assert(d.add('city', id, 'security', 101) == 100)
                end))
                return {actions={rename=function(ui)
                    ui.setText('Title', assert(d.add('city', 22, 'gold', 2)))
                end}}");
            try
            {
                current.SetValue(null, scenario);
                lua.LoadMods(new[] { mod });
                GameEvent.OnCityTurnStart.Invoke(city, scenario);
                Assert.AreEqual(40, city.gold);
                Assert.AreEqual(78, person.command.baseValue);
                Assert.AreEqual(255, person.loyalty);
                Assert.AreEqual(0.5f, scenario.Variables.foodFactor);
                Assert.AreEqual(14, city.itemStore.GetNumber(7));
                Assert.AreEqual(100, scenario.GetRelation(scenario.forceSet.Get(3), scenario.forceSet.Get(6)));
                Assert.AreEqual(100, city.security);
                var window = Build(mod);
                try
                {
                    var input = window.transform.Find("Change").GetComponent<InputField>();
                    input.onEndEdit.Invoke("edit");
                    Assert.AreEqual(42, city.gold);
                    StringAssert.StartsWith("42", window.transform.Find("Title").GetComponent<Text>().text);
                }
                finally { UnityEngine.Object.DestroyImmediate(window.gameObject); }
            }
            finally { current.SetValue(null, previous); }
        }
    }
}
