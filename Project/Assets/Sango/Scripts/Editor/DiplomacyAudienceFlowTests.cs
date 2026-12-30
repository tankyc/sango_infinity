using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Newtonsoft.Json;
using Sango.Core;
using Sango.Core.Debate;
using Sango.UI;
using UnityEngine;
using Kind = Sango.Core.DiplomacyActionType;
using Queue = Sango.Render.RenderEvent;
using Visit = Sango.Render.DiplomacyEvent;

namespace Sango.Tests.EditMode
{
    public sealed class DiplomacyAudienceFlowTests
    {
        [Test]
        public void ExactlyFiveProposalsCanGoToDebate()
        {
            CollectionAssert.AreEquivalent(new[] { Kind.Alliance, Kind.Annex, Kind.Truce, Kind.Exchange, Kind.Reinforce },
                System.Enum.GetValues(typeof(Kind)).Cast<Kind>().Where(DebateTrigger.IsDiplomacyTypeAllowed));
            var war = new DiplomacyActionDeclareWar(null, null);
            Assert.AreEqual(100, war.CalculateSuccessRate());
            Assert.AreEqual(DiplomacyRules.Result.Success, war.LastResult);
        }

        [Test]
        public void ReinforcementRepliesCheckOfficersTroopsFoodThenWeapons()
        {
            var source = new City();
            Assert.AreEqual(1, Visit.SupplyShortage(source, true));
            source.freePersons.Add(new Person());
            source.troops = 4999;
            Assert.AreEqual(2, Visit.SupplyShortage(source, true));
            source.troops++;
            Assert.AreEqual(3, Visit.SupplyShortage(source, true));
            source.food = 1;
            Assert.Zero(Visit.SupplyShortage(source, true));
            Assert.AreEqual(2, Visit.SupplyShortage(source, false));
            source.troops = 10000;
            source.food = 9999;
            Assert.AreEqual(3, Visit.SupplyShortage(source, false));
            source.food++;
            source.itemStore.Set((int)ItemStoreKindType.Horse, 4999);
            Assert.AreEqual(4, Visit.SupplyShortage(source, false));
            source.itemStore.Set((int)ItemStoreKindType.Horse, 5000);
            Assert.Zero(Visit.SupplyShortage(source, false));
        }

        sealed class Proposal : DiplomacyActionTruce
        {
            public readonly List<bool> Verdicts = new List<bool>();
            public Proposal(Force from, Force to) : base(from, to, from.mGovernor, 1000)
            {
                LastResult = DiplomacyRules.Result.Debate;
                TruceDuration = 21;
            }
            public override int CalculateSuccessRate() => throw new System.InvalidOperationException("不应重掷判定");
            public override void PerformWithoutCheck(bool success) => Verdicts.Add(success);
        }

        sealed class Match : DebateManager
        {
            public int Prompts;
            public bool DeclineStart;
            public override bool StartDebate(Person challenger, Person challenged, bool withView = true,
                DebateOutcomeOverride outcome = null, bool forceView = false) =>
                !DeclineStart && base.StartDebate(challenger, challenged, withView, outcome, forceView);

            public void Resolve(bool won)
            {
                // The local defender is drawn on the player's side in a watched match.
                // Result slots then reverse, while the registered people stay in order.
                var param = Current.DebateParam;
                int envoySide = Current.ParamGetChallenger(param);
                param.winner = won ? envoySide : 1 - envoySide;
                Finish();
            }
        }

        sealed class Ransom : DiplomacyActionExchange
        {
            public Ransom(Force from, Force to, Person captive)
                : base(from, to, from.mGovernor, 700, null, captive) => LastResult = DiplomacyRules.Result.Debate;
        }

        static Person Capture(Scenario world, int id, int merit, Force from, Force holder)
        {
            var p = world.Add(new Person
            {
                Id = id, Name = "俘将" + id, state = (int)PersonStateType.Normal, merit = merit,
                Level = new PersonLevel { Id = 1 }, BelongCity = from.CapitalCity, CurrentCity = from.CapitalCity,
                BelongCorps = from.CurRunCorps
            });
            from.CapitalCity.allPersons.Add(p);
            PersonStateSystem.ToCaptive(p, holder.CapitalCity);
            Assert.IsTrue(p.IsPrisoner);
            return p;
        }

        static Force Faction(Scenario world, int id, string name)
        {
            var ruler = world.Add(new Person
            {
                Id = id, Name = name, state = (int)PersonStateType.Governor, Level = new PersonLevel { Id = 1 }
            });
            var force = world.Add(new Force { Id = id, mGovernor = ruler, IsPlayer = id == 1 });
            var corps = world.Add(new Corps { Id = id, BelongForce = force, number = 1, ActionPoint = 60 });
            ruler.BelongCorps = force.CurRunCorps = corps;
            var city = world.Add(new City
            {
                Id = id, Name = name + "城", BelongCorps = corps, CityLevelType = new CityLevelType(),
                BuildingType = new BuildingType { Id = 1, kind = (int)BuildingKindType.City }
            });
            ruler.BelongCity = ruler.CurrentCity = city;
            if (!force.CityList.Contains(city)) force.CityList.Add(city);
            return force;
        }

        static void WithAudience(bool watch, System.Action<Scenario, Force, Force, UGUIWindow, UIDialog> run)
        {
            if (string.IsNullOrEmpty(Sango.Path.ContentRootPath)) Sango.Path.Init();
            const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            var cur = typeof(Scenario).GetProperty(nameof(Scenario.Cur));
            var previous = Scenario.Cur;
            var systems = GameSystemManager.Instance.systemMap;
            var registry = typeof(Window).GetField("windowMap", BindingFlags.Instance | BindingFlags.NonPublic);
            var oldRegistry = registry.GetValue(Window.Instance);
            var oldRoot = Game.Instance.UIRoot;
            bool enabled = GameController.Instance.Enabled;
            var oldStatics = new Dictionary<FieldInfo, object>();
            void Replace(System.Type type, string name, object value)
            {
                var field = type.GetField(name, statics);
                oldStatics.Add(field, field.GetValue(null));
                field.SetValue(null, value);
            }
            var canvas = new GameObject("Diplomacy", typeof(RectTransform), typeof(Canvas));
            var windows = new Dictionary<string, Window.WindowInfo>();
            T Register<T>(string key) where T : UGUIWindow
            {
                var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Mods/Content/Assets/UI/Prefab/" + key + ".prefab");
                var obj = UnityEngine.Object.Instantiate(prefab, canvas.transform, false);
                var win = obj.GetComponent<T>() ?? obj.AddComponent<T>();
                obj.SetActive(false);
                windows.Add(key, new Window.WindowInfo { instance = new Window.WindowInterface { ugui_instance = win } });
                return win;
            }
            try
            {
                var queue = new Queue();
                var match = new Match();
                Replace(typeof(Singleton<Queue>), "_instance", queue);
                Replace(typeof(Singleton<DebateManager>), "_instance", match);
                Replace(typeof(DebateManager), nameof(DebateManager.CreateViewHandler), null);
                Replace(typeof(DebateManager), nameof(DebateManager.ReleaseViewHandler), null);
                Replace(typeof(DebateChallengeFlow), nameof(DebateChallengeFlow.ForceNoView), false);
                Replace(typeof(DebateChallengeFlow), nameof(DebateChallengeFlow.AskWatchHandler),
                    (System.Func<string, Person, bool>)((_, _) => { match.Prompts++; return watch; }));
                foreach (var key in new[] { nameof(GameEvent.OnDebateEnd), nameof(GameEvent.OnDebateStart),
                    nameof(GameEvent.OnDiplomacyBreakAlliance), nameof(GameEvent.OnForceGainTechniquePoint),
                    nameof(GameEvent.OnDiplomacyAlliance), nameof(GameEvent.OnDiplomacyExchange),
                    nameof(GameEvent.OnPersonActionOver),
                    nameof(GameEvent.OnCorpsActionPointChange), nameof(GameEvent.OnGetJobCostAP),
                    nameof(GameEvent.OnPersonChangeBelongCity), nameof(GameEvent.OnPersonChangCurrentCity) })
                    Replace(typeof(GameEvent), key, null);
                foreach (var field in typeof(DebateConsequence).GetFields(statics))
                    if (!field.IsInitOnly && !field.IsLiteral) oldStatics.Add(field, field.GetValue(null));
                typeof(DebateConsequence).GetField("s_installed", statics).SetValue(null, false);
                DebateConsequence.Install();
                GameSystemManager.Instance.systemMap = new Dictionary<string, GameSystem>
                    { [nameof(DiplomacyManager)] = new DiplomacyManager() };
                var world = new Scenario
                {
                    Info = new ScenarioInfo { playerForceList = new[] { 1 }, turnCount = 3 },
                    Variables = new ScenarioVariables(), CommonData = new ScenarioCommonData()
                };
                cur.SetValue(null, world);
                var player = Faction(world, 1, "刘备");
                var other = Faction(world, 2, "孙权");
                typeof(Scenario).GetProperty(nameof(Scenario.CurRunForce)).SetValue(world, player);
                player.CapitalCity.NeighborList.Add(other.CapitalCity);
                other.CapitalCity.NeighborList.Add(player.CapitalCity);
                Game.Instance.UIRoot = (RectTransform)canvas.transform;
                registry.SetValue(Window.Instance, windows);
                var scene = Register<UGUIWindow>("window_city_diplomacy_scene");
                var talk = Register<UIDialog>("window_dialog4");
                Register<UIDialog>("window_dialog5");
                run(world, player, other, scene, talk);
                Assert.IsEmpty(windows.Values.Where(w => w.instance.ugui_instance.IsOpen));
            }
            finally
            {
                foreach (var info in windows.Values) info.instance.Close();
                GameDialog.Instance.Reset();
                GameController.Instance.Enabled = enabled;
                registry.SetValue(Window.Instance, oldRegistry);
                Game.Instance.UIRoot = oldRoot;
                UnityEngine.Object.DestroyImmediate(canvas);
                GameSystemManager.Instance.systemMap = systems;
                cur.SetValue(null, previous);
                foreach (var pair in oldStatics) pair.Key.SetValue(null, pair.Value);
            }
        }

        [TestCase(false, false, 0)]
        [TestCase(false, true, 1)]
        [TestCase(true, false, 1)]
        [TestCase(true, true, 0)]
        [TestCase(true, true, -1)]
        [TestCase(false, true, -2)]
        public void AdjudicatedMissionReturnsOnlyForFinalReply(bool receiving, bool watch, int winner)
        {
            WithAudience(watch, (world, player, other, scene, talk) =>
            {
                var proposal = receiving ? new Proposal(other, player) : new Proposal(player, other);
                var queue = Queue.Instance;
                var match = (Match)DebateManager.Instance;
                match.DeclineStart = winner == -2;
                Assert.True(DebateTrigger.ForceDiplomacyDebate(proposal));
                Assert.False(queue.Update(world, .01f));
                Assert.True(scene.IsOpen);
                Assert.AreEqual(receiving ? 5 : 4, talk.talkData.Count);
                talk.OnCancel();
                Assert.AreEqual(1, talk.talkData.Count);
                Assert.AreSame(proposal.Receiver.mGovernor, talk.talkData[0].person);
                talk.OnCancel();
                Assert.AreEqual(1, match.Prompts);
                Assert.False(queue.Update(world, .01f));
                if (match.DeclineStart)
                {
                    Assert.False(DebateConsequence.HasPending);
                    Assert.False(match.IsDebating);
                    StringAssert.Contains("恕难从命", talk.talkData[0].text);
                    talk.OnCancel();
                    Assert.True(queue.Update(world, .01f));
                    CollectionAssert.AreEqual(new[] { false }, proposal.Verdicts);
                    return;
                }
                Assert.True(match.IsDebating);
                var debate = match.Current;
                Assert.AreEqual(watch, debate.DebateParam.characters[receiving ? 1 : 0].control);
                Assert.IsEmpty(proposal.Verdicts);
                if (winner == -1)
                {
                    match.Abort();
                    Assert.True(queue.Update(world, .01f));
                    Assert.False(DebateConsequence.HasPending);
                    Assert.IsEmpty(proposal.Verdicts);
                }
                else
                {
                    match.Resolve(winner == 0);
                    GameEvent.OnDebateEnd?.Invoke(debate);
                    Assert.False(queue.Update(world, .01f));
                    Assert.AreEqual(2, talk.talkData.Count);
                    StringAssert.Contains(winner == 0 ? "休兵" : "恕难从命", talk.talkData[0].text);
                    StringAssert.Contains("告辞", talk.talkData[1].text);
                    talk.OnCancel();
                    Assert.True(queue.Update(world, .01f));
                    CollectionAssert.AreEqual(new[] { winner == 0 }, proposal.Verdicts);
                }
                Assert.False(scene.IsOpen);
            });
        }

        [Test]
        public void RespondentsIncludeAttachedOutpostsButExcludeAbsentOfficers()
        {
            WithAudience(false, (world, player, other, scene, talk) =>
            {
                var outpost = world.Add(new City
                    { Id = 3, Name = "关隘", BelongCity = player.CapitalCity, BelongCorps = player.CurRunCorps });
                Person Local(int id, City where) => world.Add(new Person
                {
                    Id = id, Name = "辩士" + id, state = (int)PersonStateType.Normal,
                    Level = new PersonLevel { Id = 1 }, BelongCity = outpost, CurrentCity = where,
                    BelongCorps = player.CurRunCorps
                });
                var present = Local(11, outpost);
                Local(12, other.CapitalCity);
                Local(13, outpost).missionType = (int)MissionType.PersonDiplomacy;
                var visiting = Local(14, player.CapitalCity);
                CollectionAssert.AreEquivalent(new[] { player.mGovernor, present, visiting },
                    DebateTrigger.GetDebateCandidates(player));
            });
        }

        [Test]
        public void CaptivityBlocksAllianceAndNamesTheHighestMeritPrisoner()
        {
            WithAudience(false, (world, player, other, scene, talk) =>
            {
                Capture(world, 13, 100, player, other);
                var senior = Capture(world, 14, 500, player, other);
                Assert.AreSame(senior, Visit.AllianceCaptive(player, other));
                int events = 0;
                GameEvent.OnDiplomacyAlliance = (_, _, accepted) => { Assert.False(accepted); events++; };
                var visit = new Visit();
                visit.Init(other.mGovernor, Kind.Alliance, player, player.CapitalCity, 1000, 0);
                Queue.Instance.Add(visit);
                Assert.False(Queue.Instance.Update(world, 1.1f));
                Assert.AreEqual(1, events);
                StringAssert.Contains(senior.Name, talk.talkData[3].text);
                talk.OnCancel();
                Assert.True(Queue.Instance.Update(world, .01f));
                Assert.AreEqual(1, events);
            });
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RansomSettlesOnceAndTheTravelNoticeFollowsFarewell(bool canPay)
        {
            WithAudience(false, (world, player, other, scene, talk) =>
            {
                var captive = Capture(world, 11, 100, player, other);
                var home = player.CapitalCity;
                var away = other.CapitalCity;
                home.gold = away.gold = 1000;
                int events = 0;
                GameEvent.OnDiplomacyExchange = (_, _, _, accepted) => { Assert.AreEqual(canPay, accepted); events++; };
                var queue = Queue.Instance;
                var match = (Match)DebateManager.Instance;
                Assert.True(DebateTrigger.ForceDiplomacyDebate(new Ransom(player, other, captive)));
                Assert.False(queue.Update(world, .01f));
                talk.OnCancel();
                talk.OnCancel();
                Assert.True(match.IsDebating);
                if (!canPay) home.gold = 600;
                var debate = match.Current;
                match.Resolve(true);
                GameEvent.OnDebateEnd?.Invoke(debate);
                Assert.False(queue.Update(world, .01f));
                Assert.True(scene.IsOpen);
                Assert.AreEqual(2, talk.talkData.Count);
                Assert.AreEqual(!canPay, captive.IsPrisoner);
                Assert.AreEqual(canPay ? 300 : 600, home.gold);
                Assert.AreEqual(canPay ? 1700 : 1000, away.gold);
                talk.OnCancel();
                var notice = (UIDialog)Window.Instance.GetWindow("window_dialog5").ugui_instance;
                Assert.AreEqual(canPay, notice.IsOpen);
                if (canPay)
                {
                    Assert.False(scene.IsOpen);
                    StringAssert.Contains(captive.Name, notice.content.text);
                    StringAssert.Contains("10日", notice.content.text);
                    Assert.False(queue.Update(world, .01f));
                    notice.OnSure();
                }
                Assert.True(queue.Update(world, .01f));
                Assert.AreEqual(1, events);
            });
        }
    }
}
