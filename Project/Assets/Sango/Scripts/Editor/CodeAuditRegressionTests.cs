using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.Action;
using Sango.Core.Event;
using Sango.Manager;
using Sango.Render;
using UnityEngine;
using UnityEngine.TestTools;
using File = System.IO.File;
using IOPath = System.IO.Path;

namespace Sango.Tests.EditMode
{
    // 仅构造内存对象，不依赖剧本、存档、场景或预制体。
    public class CodeAuditRegressionTests
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        Scenario previous;
        Scenario scenario;

        static FieldInfo Field(object target, string name) => target.GetType().GetField(name, Private);
        static object Invoke(object target, string name, params object[] args)
            => target.GetType().GetMethod(name, Private).Invoke(target, args);

        [SetUp]
        public void SetUp()
        {
            previous = Scenario.Cur;
            scenario = new Scenario();
            typeof(Scenario).GetProperty(nameof(Scenario.Info)).SetValue(scenario, new ScenarioInfo { turnCount = 1 });
            typeof(Scenario).GetProperty(nameof(Scenario.Variables)).SetValue(scenario, new ScenarioVariables());
            typeof(Scenario).GetProperty(nameof(Scenario.CommonData)).SetValue(scenario, new ScenarioCommonData());
            typeof(Scenario).GetProperty(nameof(Scenario.Cur)).SetValue(null, scenario);
        }

        [TearDown]
        public void TearDown()
        {
            typeof(Scenario).GetProperty(nameof(Scenario.Cur)).SetValue(null, previous);
        }

        [Test]
        public void WindowReopenedFromCloseDoesNotRetainPreviousWait()
        {
            var go = new GameObject("temporary window");
            var window = go.AddComponent<UGUIWindow>();
            try
            {
                window.Open();
                var first = new UGUIWindow.OpenSession(window);
                Assert.IsTrue(first.IsOpen);
                window.OnCloseAction = () => window.Open();
                window.Close();
                Assert.IsFalse(first.IsOpen);
                var second = new UGUIWindow.OpenSession(window);
                Assert.IsTrue(second.IsOpen);
                UnityEngine.Object.DestroyImmediate(go);
                Assert.IsFalse(second.IsOpen);
            }
            finally { if (go != null) UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void AudioRecoversAfterHostDestruction()
        {
            var audio = new AudioManager();
            try
            {
                audio.Init();
                var source = (AudioSource)Field(audio, "_bgmSource").GetValue(audio);
                audio.Init();
                Assert.AreSame(source, Field(audio, "_bgmSource").GetValue(audio));
                UnityEngine.Object.DestroyImmediate(source.gameObject);
                Assert.IsFalse(audio.IsInitialized);
                audio.StopLoopSfx();
                audio.StopAllSfx();
                audio.Update();
                Assert.AreEqual(-1, audio.PlaySfx("unused"));
                audio.Init();
                Assert.IsTrue(audio.IsInitialized);
            }
            finally { audio.Shutdown(); }
        }

        sealed class Probe : RenderEventBase
        {
            public System.Action onEnter;
            public bool throwOnExit;
            public int exits;
            public override void Enter(Scenario s) { onEnter?.Invoke(); IsDone = true; }
            public override void Exit(Scenario s)
            {
                exits++;
                if (throwOnExit) throw new InvalidOperationException("expected exit failure");
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RenderFailureUnwindsAndExitsOnce(bool nested)
        {
            var queue = RenderEvent.Instance;
            bool previousError = Log.ErrorAlwaysOn;
            try
            {
                Log.ErrorAlwaysOn = true;
                var bad = new Probe
                {
                    onEnter = () => throw new InvalidOperationException("expected entry failure"),
                    throwOnExit = true
                };
                LogAssert.Expect(LogType.Error, new Regex("expected entry failure"));
                LogAssert.Expect(LogType.Error, new Regex("expected exit failure"));
                queue.Add(nested ? new Probe { onEnter = () => queue.Add(bad) } : bad);
                Assert.IsTrue(queue.Update(scenario, 0));
                var next = new Probe();
                queue.Add(next);
                Assert.AreEqual(1, queue.EventCount);
                Assert.IsTrue(queue.Update(scenario, 0));
                Assert.AreEqual(1, bad.exits);
                Assert.AreEqual(1, next.exits);
            }
            finally { Log.ErrorAlwaysOn = previousError; queue.Reset(); }
        }

        [Test]
        public void ResetDuringEnterKeepsNewQueueIntact()
        {
            var queue = RenderEvent.Instance;
            var next = new Probe();
            try
            {
                queue.Add(new Probe { onEnter = () => { queue.Reset(); queue.Add(next); } });
                Assert.IsFalse(queue.Update(scenario, 0));
                Assert.AreEqual(1, queue.EventCount);
                Assert.IsTrue(queue.Update(scenario, 0));
                Assert.AreEqual(1, next.exits);
            }
            finally { queue.Reset(); }
        }

        [Test]
        public void PartialWriteCleansItsTemporaryFileAndPreservesOldTarget()
        {
            var write = typeof(Scenario).GetMethod("WriteFileSafely", BindingFlags.Static | BindingFlags.NonPublic);
            string target = IOPath.Combine(IOPath.GetTempPath(), Guid.NewGuid().ToString("N") + ".tmp");
            string temporary = null;
            System.Action<string> fail = path =>
            {
                temporary = path;
                File.WriteAllText(path, "partial");
                throw new System.IO.IOException("simulated write failure");
            };
            try
            {
                File.WriteAllText(target, "old");
                var failure = Assert.Throws<TargetInvocationException>(() => write.Invoke(null, new object[] { target, fail }));
                Assert.IsInstanceOf<System.IO.IOException>(failure.InnerException);
                Assert.IsNotNull(temporary);
                Assert.IsFalse(File.Exists(temporary));
                Assert.AreEqual("old", File.ReadAllText(target));
            }
            finally { File.Delete(target); if (temporary != null) File.Delete(temporary); }
        }

        [Test]
        public void MissingTemporaryFileDoesNotRemoveExistingTarget()
        {
            string target = IOPath.Combine(IOPath.GetTempPath(), Guid.NewGuid().ToString("N") + ".tmp");
            string temp = target + ".saving";
            var commit = typeof(Scenario).GetMethod("CommitTemporaryFile", BindingFlags.Static | BindingFlags.NonPublic);
            try
            {
                File.WriteAllText(target, "old");
                Assert.Throws<TargetInvocationException>(() => commit.Invoke(null, new object[] { temp, target }));
                Assert.AreEqual("old", File.ReadAllText(target));
                File.WriteAllText(temp, "new");
                commit.Invoke(null, new object[] { temp, target });
                Assert.AreEqual("new", File.ReadAllText(target));
            }
            finally { File.Delete(temp); File.Delete(target); }
        }

        Queue<Force> Forces()
        {
            scenario.Info.playerForceList = new[] { 1 };
            for (int i = 1; i <= 4; ++i)
                scenario.forceSet.Add(new Force
                {
                    Id = i, IsAlive = true, IsPlayer = i == 1,
                    mGovernor = new Person { Id = i, IsAlive = true }
                });
            scenario.MakeForceQuene();
            return (Queue<Force>)Field(scenario, "runForces").GetValue(scenario);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PromotedForceAndDeferredControlSurviveSave(bool empty)
        {
            var queue = Forces();
            queue.Dequeue();
            queue.Dequeue();
            var promoted = scenario.forceSet.Get(4);
            Assert.IsTrue(scenario.PromoteForceToRunQueueHead(promoted));
            typeof(Scenario).GetProperty(nameof(Scenario.CurRunForce)).SetValue(scenario, queue.Dequeue());
            promoted.IsPlayer = true;
            var pending = Field(promoted, "pendingPlayerControl");
            pending.SetValue(promoted, 0);
            if (empty) queue.Clear();
            Invoke(scenario, "CaptureTurnProgress");
            var field = Field(scenario, "turnProgress");
            string json = JsonConvert.SerializeObject(field.GetValue(scenario));
            field.SetValue(scenario, JsonConvert.DeserializeObject(json, field.FieldType));
            pending.SetValue(promoted, -1);
            promoted.IsPlayer = false;
            scenario.CheckPlayer();
            Invoke(scenario, "RestoreTurnProgress");
            Assert.AreSame(promoted, scenario.CurRunForce);
            Assert.IsTrue(promoted.IsPlayer);
            Assert.AreEqual(0, pending.GetValue(promoted));
            CollectionAssert.AreEqual(empty ? Array.Empty<int>() : new[] { 3 }, queue.Select(f => f.Id));
        }

        [Test]
        public void CancellingPendingTakeoverDoesNotEndAiTurn()
        {
            Forces();
            var ai = scenario.forceSet.Get(2);
            typeof(Scenario).GetProperty(nameof(Scenario.CurRunForce)).SetValue(scenario, ai);
            Assert.IsTrue(ForceControlService.TrySetPlayerControl(ai, true));
            Assert.IsTrue(ForceControlService.TrySetPlayerControl(ai, false));
            Assert.AreEqual(-1, Field(ai, "pendingPlayerControl").GetValue(ai));
            Assert.IsFalse(ai.ActionOver);
            Assert.IsFalse(ai.IsPlayer);
            CollectionAssert.AreEqual(new[] { 1 }, scenario.Info.playerForceList);
        }

        [Test]
        public void MissingLegacyForceDoesNotDrainTurn()
        {
            var queue = Forces();
            scenario.Info.curForceId = 99;
            Invoke(scenario, "RestoreTurnProgress");
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, queue.Select(f => f.Id));
        }

        [Test]
        public void RebuildingQueueDoesNotDuplicateForcesAndEmptyStepIsSafe()
        {
            var queue = Forces();
            scenario.Info.playerForceList = new[] { 1, 1, 3 };
            scenario.MakeForceQuene();
            CollectionAssert.AreEqual(new[] { 1, 3, 2, 4 }, queue.Select(f => f.Id));
            queue.Clear();
            Scenario.NextForce();
            Assert.IsFalse(scenario.IsAlive);
        }

        [Test]
        public void ForceCountWindowUsesActualTurns()
        {
            Forces();
            Assert.AreEqual(0, scenario.GetForceCountHighDiff(4));
            scenario.forceSet.Get(4).IsAlive = false;
            scenario.Info.turnCount++;
            Assert.AreEqual(-1, scenario.GetForceCountHighDiff(4));
            scenario.Info.turnCount = 30;
            Assert.AreEqual(0, scenario.GetForceCountHighDiff(4));
        }

        [TestCase(2, 0)]
        [TestCase(0, 2)]
        [TestCase(0, 0)]
        public void LoadDoesNotConsumeActionOrFireEvents(int extra, int refunds)
        {
            var troop = new Troop { ActionOverCount = extra, MoveRefundCount = refunds };
            int events = 0;
            var saved = GameEvent.OnTroopActionOver;
            try
            {
                GameEvent.OnTroopActionOver = _ => events++;
                troop.ActionOver = true;
                troop.moveCostUsedThisTurn = 7;
                events = 0;
                string json = JsonConvert.SerializeObject(troop);
                var restored = JsonConvert.DeserializeObject<Troop>(json);
                Assert.AreEqual(0, events);
                Assert.AreEqual(troop.ActionOver, restored.ActionOver);
                Assert.AreEqual(extra > 0, restored.isExtraAction);
                Assert.AreEqual(refunds > 0, restored.moveOnly);
                Assert.AreEqual(troop.ActionOverCount, restored.ActionOverCount);
                Assert.AreEqual(troop.MoveRefundCount, restored.MoveRefundCount);
                Assert.AreEqual(7, restored.moveCostUsedThisTurn);
            }
            finally { GameEvent.OnTroopActionOver = saved; }
        }

        [TestCase(true, false, true)]
        [TestCase(false, true, false)]
        [TestCase(true, true, false)]
        [TestCase(false, false, false)]
        public void ImmunityHonorsBothFilters(bool byId, bool byKind, bool allowSecond)
        {
            scenario.CommonData.Buffs.Add(new Buff { Id = 1, kind = 9 });
            scenario.CommonData.Buffs.Add(new Buff { Id = 2, kind = 5 });
            scenario.CommonData.Buffs.Add(new Buff { Id = 3, kind = 8 });
            var filter = new TroopPreventBuff();
            if (byId) Field(filter, "buffIds").SetValue(filter, new[] { 1 });
            if (byKind) Field(filter, "buffKinds").SetValue(filter, new[] { 5 });
            bool Allowed(int id)
            {
                var flag = new Core.Tools.OverrideData<bool>(true);
                Invoke(filter, "OnTroopCheckBuff", new Troop(), id, flag);
                return flag.Value;
            }
            Assert.AreEqual(!byId && byKind, Allowed(1));
            Assert.AreEqual(allowSecond, Allowed(2));
            Assert.AreEqual(byId || byKind, Allowed(3));
        }

        [Test]
        public void RejectedBuffDoesNotNotifySpreadListeners()
        {
            int events = 0;
            var check = GameEvent.OnTroopCheckBuff;
            var applied = GameEvent.OnTroopBuffApplied;
            try
            {
                GameEvent.OnTroopCheckBuff = (troop, id, allowed) => allowed.Value = false;
                GameEvent.OnTroopBuffApplied = (troop, id, src, turns) => events++;
                Assert.IsFalse(new Troop().TryAddBuff(1, 2, null));
                Assert.AreEqual(0, events);
            }
            finally { GameEvent.OnTroopCheckBuff = check; GameEvent.OnTroopBuffApplied = applied; }
        }


        (Force sender, Force receiver, City home, City destination, Person envoy) Embassy()
        {
            var cityType = new BuildingType { Id = 1, kind = (int)BuildingKindType.City };
            scenario.CommonData.BuildingTypes.Add(cityType);
            City Capital(int id)
            {
                var force = new Force { Id = id, IsAlive = true, Name = "F" + id };
                var corps = new Corps { Id = id, BelongForce = force, IsAlive = true, number = 1, ActionPoint = 20 };
                var city = new City { Id = id + 3, IsAlive = true, BelongCorps = corps,
                    BuildingType = cityType, gold = 1500, Name = "C" + id };
                force.mGovernor = new Person { Id = id, IsAlive = true, BelongCity = city, CurrentCity = city,
                    BelongCorps = corps, state = (int)PersonStateType.Governor, Name = "G" + id };
                scenario.Add(force);
                scenario.Add(corps);
                scenario.Add(city);
                scenario.Add(force.mGovernor);
                if (!force.CityList.Contains(city)) force.CityList.Add(city);
                return city;
            }
            City home = Capital(1), away = Capital(2);
            home.NeighborList.Add(away);
            away.NeighborList.Add(home);
            var envoy = new Person { Id = 3, IsAlive = true, Name = "envoy", BelongCity = home, CurrentCity = home,
                BelongCorps = home.BelongCorps, state = (int)PersonStateType.Normal };
            scenario.Add(envoy);
            home.freePersons.Add(envoy);
            return (home.BelongForce, away.BelongForce, home, away, envoy);
        }

        [Test]
        public void GiftPaidOnceEvenWhenRemainingGoldIsBelowGift()
        {
            var (a, b, payer, payee, envoy) = Embassy();
            var manager = new DiplomacyManager();
            var gift = new DiplomacyActionSendGift(a, b, envoy, 1000);
            Assert.IsTrue(manager.DispatchDiplomat(gift));
            Assert.IsFalse(manager.DispatchDiplomat(gift));
            Assert.AreEqual(500, payer.gold);
            Assert.AreEqual(1500, payee.gold);
            Assert.IsTrue(manager.ExecuteDiplomacyMission(envoy, DiplomacyActionType.SendGift, b, 1000));
            Assert.AreEqual(500, payer.gold);
            Assert.AreEqual(2500, payee.gold);
        }

        [TestCase(1, 6)]
        [TestCase(21, 21)]
        [TestCase(90, 72)]
        public void TruceCarriesNegotiatedDuration(int requested, int expected)
        {
            var (a, b, payer, _, envoy) = Embassy();
            var manager = new DiplomacyManager();
            var truce = new DiplomacyActionTruce(a, b, envoy, 1000) { TruceDuration = requested };
            Assert.IsTrue(manager.DispatchDiplomat(truce));
            Assert.AreEqual(expected, envoy.missionParams4);
            Assert.AreEqual(500, payer.gold);
            Assert.IsTrue((bool)Invoke(manager, "IsDiplomacyInProgress", a, b, DiplomacyActionType.Truce));
            manager.ExecuteDiplomacyMission(true, envoy, DiplomacyActionType.Truce, b, 1000, envoy.missionParams4);
            Assert.AreEqual(1, a.AllianceList.Count);
            Assert.AreEqual(expected, a.AllianceList[0].leftCount);
            Assert.AreEqual(500, payer.gold);
        }

        [TestCase(9, 1500)]
        [TestCase(10, 999)]
        public void FailedDispatchHasNoSideEffects(int ap, int gold)
        {
            var (a, b, payer, _, envoy) = Embassy();
            scenario.CommonData.JobTypes.Add(new JobType { Id = (int)CityJobType.Alliance, costAP = 10 });
            payer.BelongCorps.ActionPoint = ap;
            payer.gold = gold;
            var manager = new DiplomacyManager();
            var action = new DiplomacyActionAlliance(a, b, envoy, 1000);
            Assert.IsFalse(manager.DispatchDiplomat(action));
            Assert.AreEqual(gold, payer.gold);
            Assert.AreEqual(ap, payer.BelongCorps.ActionPoint);
            Assert.IsTrue(payer.freePersons.Contains(envoy));
            Assert.IsTrue(envoy.IsFree);
        }

        [Test]
        public void AbilityResearchRechecksOwnerAndExactCost()
        {
            var (a, b, city, _, _) = Embassy();
            a.IsPlayer = true;
            var ability = new Ability { Id = 10, timeCost = 1 };
            int cost = AbilityStudySystem.ResearchActionPointCost;
            int price = AbilityStudySystem.ResearchGoldCost;
            Assert.Greater(cost, 0);
            city.BelongCorps.ActionPoint = cost - 1;
            Assert.IsFalse(AbilityStudySystem.StartResearchAt(a, scenario, city, ability));
            city.BelongCorps.ActionPoint = cost;
            Assert.IsFalse(AbilityStudySystem.StartResearchAt(b, scenario, city, ability));
            Assert.AreEqual(1500, city.gold);
            Assert.IsTrue(AbilityStudySystem.StartResearchAt(a, scenario, city, ability));
            Assert.AreEqual(0, city.BelongCorps.ActionPoint);
            Assert.AreEqual(1500 - price, city.gold);
        }

        [Test]
        public void OverBudgetCorpsResumesAfterCompletedCommand()
        {
            var config = typeof(AIConfig).GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
            var clock = typeof(AIDecisionScheduler).GetField("frameStartTicks", BindingFlags.Static | BindingFlags.NonPublic);
            object previousConfig = config.GetValue(null);
            object previousClock = clock.GetValue(null);
            try
            {
                config.SetValue(null, new AIConfig { useFrameBudget = true, aiFrameBudgetMs = 1 });
                clock.SetValue(null, System.Diagnostics.Stopwatch.GetTimestamp() - System.Diagnostics.Stopwatch.Frequency);
                var corps = new Corps { AIPrepared = true };
                int completed = 0;
                corps.AICommandQueue.Enqueue((c, s) => { completed += 1; return true; });
                corps.AICommandQueue.Enqueue((c, s) => { completed += 10; return true; });
                Assert.IsFalse(corps.DoAI(scenario));
                Assert.AreEqual(1, completed);
                Assert.IsTrue(corps.DoAI(scenario));
                Assert.AreEqual(11, completed);
            }
            finally { config.SetValue(null, previousConfig); clock.SetValue(null, previousClock); }
        }


        [Test]
        public void BuffRefreshNotifiesOncePerApplicationWithoutDuplicatingInstance()
        {
            scenario.CommonData.Buffs.Add(new Buff { Id = 12 });
            var troop = new Troop();
            var check = GameEvent.OnTroopCheckBuff;
            var applied = GameEvent.OnTroopBuffApplied;
            try
            {
                GameEvent.OnTroopCheckBuff = null;
                int events = 0;
                GameEvent.OnTroopBuffApplied = (target, id, src, turns) => events++;
                Assert.IsTrue(troop.TryAddBuff(12, 1, null));
                Assert.IsTrue(troop.TryAddBuff(12, 3, null));
                Assert.AreEqual(1, troop.buffManager._buffs.Count);
                Assert.AreEqual(2, events);
            }
            finally { GameEvent.OnTroopCheckBuff = check; GameEvent.OnTroopBuffApplied = applied; }
        }

        [Test]
        public void DialogueResetClearsChallengesWithoutPlayingCallbacks()
        {
            var duel = typeof(Core.Duel.DuelChallengeFlow).GetProperty("IsPending");
            var debate = typeof(Core.Debate.DebateChallengeFlow).GetProperty("IsPending");
            bool enabled = GameController.Instance.Enabled;
            try
            {
                duel.SetValue(null, true);
                debate.SetValue(null, true);
                var dialog = new GameDialog();
                int accepted = 0;
                dialog.dialogDatas.Add(new GameDialog.DialogData { sureAction = () => accepted++ });
                dialog.Reset();
                Assert.IsFalse(Core.Duel.DuelChallengeFlow.IsPending);
                Assert.IsFalse(Core.Debate.DebateChallengeFlow.IsPending);
                Assert.IsEmpty(dialog.dialogDatas);
                Assert.AreEqual(0, accepted);
            }
            finally
            {
                duel.SetValue(null, false);
                debate.SetValue(null, false);
                GameController.Instance.Enabled = enabled;
            }
        }

        sealed class DiagnosticCommand : GameSystem
        {
            public int updates;
            public override void Update() => updates++;
        }

        [Test]
        public void DumpDoesNotTickActiveCommand()
        {
            var manager = new GameSystemManager();
            var command = new DiagnosticCommand();
            typeof(GameSystemManager).GetProperty("CurrentCommand").SetValue(manager, command);
            StringAssert.Contains(nameof(DiagnosticCommand), manager.Dump());
            Assert.AreEqual(0, command.updates);
        }

        [Test]
        public void SuccessfulEventConsumesExactlyOneQuota()
        {
            var manager = new ScenarioEventManager();
            Field(manager, "runningEventId").SetValue(manager, 42);
            Field(manager, "firedThisTurn").SetValue(manager, 1);
            Invoke(manager, "OnEventFinished", 42, 9, true);
            Invoke(manager, "OnEventFinished", 42, 9, true);
            Assert.AreEqual(1, manager.GetFireCount(42));
            Assert.AreEqual(1, manager.FiredThisTurn);
            Assert.IsFalse(manager.IsPlaying);
        }

        [Test]
        public void ReinforcementsRetainDestinationAndPayOnlyAfterValidation()
        {
            var (a, b, home, _, envoy) = Embassy();
            var enemy = new City { Id = 8, BelongCorps = new Corps { BelongForce = new Force { Id = 3 } } };
            scenario.citySet.Add(enemy);
            var alliance = new Alliance { allianceType = AllianceType.Alliance, leftCount = 6, IsAlive = true };
            alliance.ForceList.Add(a);
            alliance.ForceList.Add(b);
            a.AllianceList.Add(alliance);
            b.AllianceList.Add(alliance);
            var manager = new DiplomacyManager();
            var action = new DiplomacyActionReinforce(a, b, envoy, 1000) { ReinforceCity = enemy };
            scenario.CommonData.JobTypes.Add(new JobType { Id = (int)CityJobType.Alliance, costAP = 10 });
            home.BelongCorps.ActionPoint = 9;
            Assert.IsFalse(manager.DispatchDiplomat(action));
            Assert.AreEqual(1500, home.gold);
            home.BelongCorps.ActionPoint = 10;
            Assert.IsTrue(manager.DispatchDiplomat(action));
            Assert.AreEqual(500, home.gold);
            Assert.AreEqual(0, home.BelongCorps.ActionPoint);
            var restored = (DiplomacyActionReinforce)Invoke(manager, "CreateMissionAction",
                DiplomacyActionType.Reinforce, a, b, envoy, envoy.missionParams3, envoy.missionParams4, 0);
            Assert.AreSame(enemy, restored.ReinforceCity);
            Assert.IsTrue(restored.CanPerform());
        }

        [Test]
        public void StaleDialogCloseCannotCancelNewerWait()
        {
            var dialog = new GameDialog();
            Field(dialog, "hasCurrent").SetValue(dialog, true);
            Field(dialog, "curSeq").SetValue(dialog, 12);
            dialog.OnWindowClosed(11, false, false);
            Assert.IsTrue(dialog.HasCurrent);
        }

        [Test]
        public void SaveWaitTargetsTheSelectedSlot()
        {
            var pending = typeof(Scenario).GetField("pendingSaveWrites", BindingFlags.NonPublic | BindingFlags.Static);
            var tasks = (Dictionary<string, System.Threading.Tasks.Task<bool>>)pending.GetValue(null);
            var write = new System.Threading.Tasks.TaskCompletionSource<bool>();
            string key = Guid.NewGuid().ToString("N");
            tasks.Add(key, write.Task);
            try
            {
                Assert.IsTrue(Scenario.IsSavePending(key));
                Assert.IsFalse(Scenario.IsSavePending(key + "-other"));
                write.SetResult(false);
                Assert.IsFalse(Scenario.IsSavePending(key));
            }
            finally { tasks.Remove(key); }
        }

        [Test]
        public void InterruptedEventReleasesQuota()
        {
            var manager = new ScenarioEventManager();
            Field(manager, "runningEventId").SetValue(manager, 42);
            Field(manager, "firedThisTurn").SetValue(manager, 1);
            var runner = new EventRunner();
            typeof(EventRunner).GetProperty("Context").SetValue(runner, new EventContext { definition = new EventDefinition() });
            int calls = 0;
            Field(runner, "onFinished").SetValue(runner, new System.Action<bool>(ok =>
            {
                calls++;
                Assert.IsFalse(ok);
                Invoke(manager, "OnEventFinished", 42, 9, ok);
            }));
            runner.OnDestroy();
            runner.OnDestroy();
            Assert.AreEqual(1, calls);
            Assert.AreEqual(0, manager.FiredThisTurn);
            Assert.IsFalse(manager.IsPlaying);
        }

        [Test]
        public void EventFiltersResolveOwnerAndLocation()
        {
            var manager = new ScenarioEventManager();
            var def = new EventDefinition();
            var corps = new Corps { BelongForce = new Force { Id = 3 } };
            var person = new Person { BelongCorps = corps, CurrentCity = new City { Id = 7 } };
            bool Match(int id)
            {
                def.Trigger.ScopeId = id;
                return (bool)Invoke(manager, "MatchScope", def, person, null);
            }
            def.Trigger.Scope = EventTriggerScope.SpecificForce;
            Assert.IsTrue(Match(3));
            Assert.IsFalse(Match(2));
            def.Trigger.Scope = EventTriggerScope.SpecificCity;
            Assert.IsTrue(Match(7));
            Assert.IsFalse(Match(2));
            Assert.IsFalse((bool)Invoke(manager, "MatchScope", def, null, null));
            var old = new Cell(1, 1);
            var destination = new Cell(2, 1);
            typeof(Cell).GetProperty("BelongCity").SetValue(old, new City { Id = 7 });
            typeof(Cell).GetProperty("BelongCity").SetValue(destination, new City { Id = 2 });
            var troop = new Troop { cell = old };
            Assert.IsTrue((bool)Invoke(manager, "MatchScope", def, troop, destination));
            Assert.IsFalse((bool)Invoke(manager, "MatchScope", def, troop, old));
        }

        ScenarioEventManager EventManager(params EventDefinition[] definitions)
        {
            scenario.Variables.eventSystemEnabled = true;
            var manager = new ScenarioEventManager();
            foreach (var definition in definitions)
                Invoke(manager.Database, "AddOrReplace", definition);
            Invoke(manager.Database, "RebuildIndex");
            typeof(EventDatabase).GetProperty("Loaded").SetValue(manager.Database, true);
            return manager;
        }

        [Test]
        public void EventIndicesPreserveOrderGlobalStateAndFirstDuplicate()
        {
            var a = new EventDefinition { Id = 1, Priority = 2 };
            var b = new EventDefinition { Id = 2, Priority = 5, AlwaysEnabled = true };
            var c = new EventDefinition { Id = 3, Priority = 5 };
            var manager = EventManager(a, b, c);
            EventDefinition[] Ordered(bool fixedOnly) =>
                (EventDefinition[])Invoke(manager.Database, "GetOrdered", EventTriggerKind.TurnStart, fixedOnly);
            CollectionAssert.AreEqual(new[] { b, c, a }, Ordered(false));
            CollectionAssert.AreEqual(new[] { a, b, c }, manager.Database.GetByKind(EventTriggerKind.TurnStart));
            CollectionAssert.AreEqual(new[] { b }, Ordered(true));
            c.AlwaysEnabled = true;
            c.Priority = 9;
            Invoke(manager.Database, "RebuildIndex");
            CollectionAssert.AreEqual(new[] { c, b }, Ordered(true));

            var first = new EventRunState { EventId = 4 };
            scenario.EventStates = new List<EventRunState> { null, first, new EventRunState { EventId = 4 } };
            Assert.AreSame(first, manager.GetState(4, true));
            Assert.IsNull(manager.GetState(9, false));
            manager.SetGlobalFlag("win", true);
            Assert.IsTrue(manager.GetGlobalFlag("win"));
            Assert.AreEqual(4, scenario.EventStates.Count);
            var next = new EventRunState { EventId = 4 };
            scenario.EventStates = new List<EventRunState> { next, null, null, null };
            Assert.AreSame(next, manager.GetState(4, false));
            Assert.IsFalse(manager.GetGlobalFlag("win"));
            scenario.EventStates[0] = new EventRunState { EventId = 11 };
            Invoke(manager, "OnGameLoad", scenario);
            Assert.AreSame(scenario.EventStates[0], manager.GetState(11, false));
        }

        [Test]
        public void EventDiagnosticReasonsTrackInputs()
        {
            var d = new EventDefinition { Id = 9 };
            var manager = EventManager(d);
            d.Trigger.Chance = 0;
            scenario.Info.year = 200;
            string Reason()
            {
                Assert.IsFalse(manager.TryFireEvent(d, EventTriggerKind.TurnStart, (SangoObject)null));
                return manager.GetState(d.Id, false).LastFailReason;
            }
            string miss = Reason();
            Assert.AreEqual("触发概率未命中（0%）", miss);
            Assert.AreSame(miss, Reason());
            d.Trigger.EarliestYear = 205;
            Assert.AreEqual("当前年份 200 不在 205~0 区间", Reason());
            scenario.Info.year++;
            d.Trigger.LatestYear = 215;
            Assert.AreEqual("当前年份 201 不在 205~215 区间", Reason());
            d.Trigger.EarliestYear = 201;
            Assert.AreEqual(miss, Reason());
        }

        [Test]
        public void LoadingUsesOriginalYearWithoutReplayingIntroduction()
        {
            var definition = new EventDefinition { Id = 7 };
            definition.Trigger.Kind = EventTriggerKind.ScenarioStart;
            definition.Trigger.Chance = 0;
            var manager = EventManager(definition);
            scenario.Info.isSave = true;
            scenario.Info.startYear = 200;
            scenario.Info.year = 210;
            Invoke(manager, "OnScenarioStart", scenario);
            Assert.AreEqual(200, manager.ScenarioStartYear);
            Assert.AreEqual(0, manager.EvaluatedThisTurn);
            scenario.Info.isSave = false;
            scenario.Info.startYear = 0;
            Invoke(manager, "OnScenarioStart", scenario);
            Assert.AreEqual(210, manager.ScenarioStartYear);
            Assert.AreEqual(1, manager.EvaluatedThisTurn);
        }

        [Test]
        public void EventWaitDoesNotBlockTimerWithAnInputWait()
        {
            var runner = new EventRunner();
            typeof(EventRunner).GetProperty("Context").SetValue(runner, new EventContext());
            Invoke(runner, "SetWaitTimer", 1000f);
            Assert.IsTrue(runner.IsWaiting);
            Assert.IsFalse((bool)Field(runner, "waiting").GetValue(runner));
            runner.Update();
            Assert.AreEqual(1000f - Time.deltaTime, (float)Field(runner, "waitTimer").GetValue(runner), 0.0001f);
            Invoke(runner, "SetWaitTimer", 0f);
            Assert.IsFalse(runner.IsWaiting);
            Invoke(runner, "SetWaiting", true);
            Assert.IsTrue(runner.IsWaiting);
        }

        [Test]
        public void EventChoiceCallbackKeepsTheNextChoice()
        {
            var choice = new PlayerChoice();
            Field(choice, "windowName").SetValue(choice, string.Empty);
            var next = new[] { new PlayerChoice.ChoiceData { lab = "B" } };
            int count = 0;
            choice.choiceDatas = new[] { new PlayerChoice.ChoiceData
                { call = () => { count++; choice.choiceDatas = next; } } };
            choice.OnDestroy();
            Assert.AreEqual(1, count);
            Assert.AreSame(next, choice.choiceDatas);
        }

        [Test]
        public void ParallelStagesReadCurrentVariablesAndRespectDisabled()
        {
            var runner = new EventRunner();
            var context = new EventContext { state = new EventRunState(), definition = new EventDefinition() };
            typeof(EventRunner).GetProperty("Context").SetValue(runner, context);
            JObject Add(bool disabled) => new JObject
            {
                ["Op"] = (int)EventOpType.SetVar, ["Disabled"] = disabled,
                ["Params"] = new JObject { ["Var"] = "X", ["Op"] = "Add", ["Value"] = "#Y" }
            };
            var ops = new JArray(Add(true), Add(false));
            var stage = new EventStage { Op = EventOpType.Parallel, Params = new JObject { ["Ops"] = ops } };
            context.SetVar("Y", 2);
            Invoke(runner, "OpParallel", stage);
            Assert.AreEqual(2, context.GetVar("X"));
            context.SetVar("Y", 7);
            Invoke(runner, "OpParallel", stage);
            Assert.AreEqual(9, context.GetVar("X"));
            ops[1] = Add(true);
            Invoke(runner, "OpParallel", stage);
            Assert.AreEqual(9, context.GetVar("X"));
            ops[1]["Disabled"] = false;
            ops[1]["Op"] = "SetVar";
            ops[1]["Params"]["Value"] = 3;
            Invoke(runner, "OpParallel", stage);
            Assert.AreEqual(12, context.GetVar("X"));
            ops[1] = new JObject { ["op"] = "setvar",
                ["params"] = new JObject { ["Var"] = "X", ["Value"] = 8 } };
            Invoke(runner, "OpParallel", stage);
            Assert.AreEqual(8, context.GetVar("X"));
            Assert.IsFalse((bool)Field(runner, "skipPresentation").GetValue(runner));
        }

        [Test]
        public void ScheduledEntityIsRestoredBeforeResolvingDerivedSlots()
        {
            var p = new Person { Id = 5, IsAlive = true, CurrentCity = new City { Id = 8 } };
            scenario.personSet.Add(p);
            var d = new EventDefinition { Id = 17, Slots = new List<EventActorSlot> {
                new EventActorSlot { Key = "P", Type = EventSlotType.Person, Source = EventSlotSource.EventEntity }
            }};
            d.Trigger.DelayTurns = 1;
            var manager = EventManager(d);
            Assert.IsFalse(manager.TryFireEvent(d, EventTriggerKind.JobFinished, p));
            Assert.AreEqual(1, scenario.ScheduledEvents.Count);
            Assert.AreEqual(5, scenario.ScheduledEvents[0].BoundSlots.Single().Id);
            d.Slots.Add(new EventActorSlot { Key = "C", Type = EventSlotType.City,
                Source = EventSlotSource.DerivedOfSlot, SourceArg = "P.CurrentCity" });
            // 空组合恒失败，确保测试在槽位成功后、防止真正启动演出。
            d.Conditions = new JObject { ["Type"] = "and" };
            scenario.Info.turnCount++;
            Invoke(manager, "ProcessScheduledQueue", scenario);
            Assert.AreEqual(0, scenario.ScheduledEvents.Count);
            StringAssert.Contains("and", manager.GetState(17, false).LastFailReason);
        }

        [Test]
        public void ScheduledBindingsAreIsolatedAndRejectRecycledTroops()
        {
            var manager = EventManager();
            var troop = new Troop { Id = 1 };
            scenario.troopsSet.Add(troop);
            var context = new EventContext();
            context.BindSlot("T", EventSlotType.Troop, troop);
            manager.Schedule(12, 1, 0, 0, context.boundSlots, null, 11);
            var item = scenario.ScheduledEvents.Single();
            context.BindSlot("T", EventSlotType.Troop, new Troop { Id = 4 });
            Assert.AreEqual(1, item.BoundSlots.Single().Id);
            Assert.AreSame(troop, EventConditionEvaluator.ResolveSlots(item.BoundSlots).GetSlot("T"));
            var other = new List<BoundSlotRef>(item.BoundSlots);
            scenario.Remove(troop);
            scenario.troopsSet.Add(new Troop { Id = 1 });
            Assert.AreEqual(-1, item.BoundSlots.Single().Id);
            Assert.IsNull(EventConditionEvaluator.ResolveSlots(item.BoundSlots).GetSlot("T"));
            Assert.IsNull(EventConditionEvaluator.ResolveSlots(other).GetSlot("T"));
        }

        [Test]
        public void EventSlotsRespectExclusionsAlternativesAndTies()
        {
            var force = new Force { Id = 1 };
            var corps = new Corps { Id = 1, BelongForce = force };
            var a = new Person { Id = 1, IsAlive = true, loyalty = 50, BelongCorps = corps };
            var b = new Person { Id = 4, IsAlive = true, loyalty = 50, BelongCorps = corps };
            scenario.personSet.Add(a);
            scenario.personSet.Add(b);
            var context = new EventContext { eventEntity = a };
            context.BindSlot("F", EventSlotType.Force, force);
            context.BindSlot("Other", EventSlotType.Force, new Force { Id = 2 });
            context.BindSlot("First", EventSlotType.Person, a);
            var slot = new EventActorSlot { Key = "Pick", Source = EventSlotSource.ForceBestPerson,
                SourceArg = "loyalty", ScopeSlot = "F", Filters = new EventSlotFilter() };
            Assert.AreSame(a, EventSlotResolver.Resolve(slot, context));
            slot.Filters.ExcludeSlotKeys = new List<string> { "First" };
            Assert.AreSame(b, EventSlotResolver.Resolve(slot, context));
            slot.Filters.SameForceAsSlot = new List<string> { "Other" };
            Assert.IsNull(EventSlotResolver.Resolve(slot, context));
            slot.Filters.SameForceAsSlot[0] = "F";
            slot.Filters.SkillIdList = new List<int> { 987654 };
            Assert.IsNull(EventSlotResolver.Resolve(slot, context));
            var alt = new EventActorSlot { Key = "Backup", Alternatives = new List<EventSlotAlternative> {
                new EventSlotAlternative { Source = EventSlotSource.EventEntity }
            }};
            Assert.IsTrue(EventSlotResolver.Validate(alt, out string reason), reason);
            Assert.AreSame(a, EventSlotResolver.Resolve(alt, context));
        }

        [Test]
        public void DiplomacyCarriesBothParticipantsAndJobFilterSeesEdits()
        {
            var d = new EventDefinition { Id = 23, Slots = new List<EventActorSlot> {
                new EventActorSlot { Key = "B", Type = EventSlotType.Force, Source = EventSlotSource.EventEntity2 }
            }};
            d.Trigger.Kind = EventTriggerKind.DiplomacyAlliance;
            d.Trigger.Chance = 0;
            var manager = EventManager(d);
            Invoke(manager, "OnDiplomacyAlliance", new Force { Id = 1 }, new Force { Id = 2 }, true);
            StringAssert.Contains("触发概率", manager.GetState(23, false).LastFailReason);
            d.Slots.Clear();
            d.Trigger.JobTypes = new List<string> { "None" };
            var actor = new Person { missionType = 0 };
            manager.TryFireEvent(d, EventTriggerKind.JobFinished, actor);
            StringAssert.Contains("触发概率", manager.GetState(23, false).LastFailReason);
            d.Trigger.JobTypes[0] = "TroopReturnCity";
            manager.TryFireEvent(d, EventTriggerKind.JobFinished, actor);
            StringAssert.Contains("当前任务", manager.GetState(23, false).LastFailReason);
        }

        [Test]
        public void DisabledCandidatesDoNotStarveTheNextEnabledEvent()
        {
            var definitions = new EventDefinition[201];
            for (int i = 0; i < definitions.Length; i++)
            {
                var def = new EventDefinition { Id = i + 1, Enabled = i == 200 };
                def.Trigger.Chance = 0;
                definitions[i] = def;
            }
            var manager = EventManager(definitions);
            manager.EvaluateKind(EventTriggerKind.TurnStart, null);
            Assert.AreEqual(1, manager.EvaluatedThisTurn);
            Assert.IsNotNull(manager.GetState(201, false));
            Assert.IsNull(manager.GetState(1, false));
            scenario.Variables.eventSystemEnabled = false;
            manager.EvaluateKind(EventTriggerKind.TurnStart, null);
            Assert.AreEqual(1, manager.EvaluatedThisTurn);
        }

        [Test]
        public void WorldUnifiedSurvivesBusyPlaybackAndFullRegularBudget()
        {
            var ending = new EventDefinition { Id = 83, Level = EventLevel.Critical, AlwaysEnabled = true };
            ending.Trigger.Kind = EventTriggerKind.WorldUnified;
            ending.Trigger.Chance = 0;
            var manager = EventManager(ending);
            scenario.Variables.eventSystemEnabled = false;
            Field(manager, "evaluatedThisTurn").SetValue(manager, 200);
            Field(manager, "runningEventId").SetValue(manager, 8);
            try
            {
                var force = new Force { Id = 1 };
                Invoke(manager, "OnWorldUnified", force);
                Invoke(manager, "OnWorldUnified", force);
                Invoke(manager, "RetryWorldUnified", scenario, 0f);
                Assert.IsNull(manager.GetState(83, false));
                Field(manager, "runningEventId").SetValue(manager, 0);
                Invoke(manager, "RetryWorldUnified", scenario, 0f);
                Assert.IsNull(Field(manager, "pendingWorldUnified").GetValue(manager));
                StringAssert.Contains("触发概率", manager.GetState(83, false).LastFailReason);
                Assert.AreEqual(200, manager.EvaluatedThisTurn);
            }
            finally { Invoke(manager, "ClearPendingWorldUnified"); }
        }

        [Test]
        public void DeferredJobsKeepResultAndReleaseTheSnapshot()
        {
            var d = new EventDefinition { Id = 24 };
            d.Trigger.Kind = EventTriggerKind.JobSettled;
            d.Trigger.JobResults = new List<int> { 7 };
            d.Trigger.Chance = 0;
            var manager = EventManager(d);
            var dialog = GameDialog.Instance;
            var current = Field(dialog, "hasCurrent");
            object old = current.GetValue(dialog);
            try
            {
                current.SetValue(dialog, true);
                var troop = new Troop { Id = 4 };
                for (int i = 0; i < 32; i++)
                    Invoke(manager, "OnTroopEnterCell", troop, null, null);
                Assert.AreEqual(0, manager.DeferredCount);
                Invoke(manager, "OnCityJobSearchingSettled", new Person(), null, 7, null);
                Assert.AreEqual(1, manager.DeferredCount);
                current.SetValue(dialog, false);
                Invoke(manager, "DrainDeferred");
                Assert.AreEqual(0, manager.DeferredCount);
                Assert.AreEqual(0, ((System.Collections.IList)Field(manager, "deferBuffer").GetValue(manager)).Count);
                StringAssert.Contains("触发概率", manager.GetState(24, false).LastFailReason);
            }
            finally { current.SetValue(dialog, old); }
        }

        [Test]
        public void CityCandidateUnionIsStableAndClearsBeforeReuse()
        {
            var type = typeof(EventSlotResolver).GetNestedType("PersonCandidates", BindingFlags.NonPublic);
            var work = type.GetMethod("Rent").Invoke(null, null);
            var list = (List<Person>)type.GetField("ordered").GetValue(work);
            var collect = typeof(EventSlotResolver).GetMethod("CollectFromList", BindingFlags.Static | BindingFlags.NonPublic);
            var a = new Person { Id = 2 };
            var b = new Person { Id = 1 };
            var c = new Person { Id = 3 };
            try
            {
                void Add(params Person[] people) =>
                    collect.Invoke(null, new object[] { people.ToList(), work, null, null });
                Add(a, b, a, null);
                Add(b, c);
                Add(c, a);
                CollectionAssert.AreEqual(new[] { a, b, c }, list);
            }
            finally { type.GetMethod("Release").Invoke(work, null); }
            Assert.AreEqual(0, list.Count);
        }

        [Test]
        public void BuildDirectMaxLevelVariableDefaultsFalseAndRoundTripsJson()
        {
            var defaults = new ScenarioVariables();
            Assert.IsFalse(defaults.buildDirectMaxLevel);

            var fromEmpty = JsonConvert.DeserializeObject<ScenarioVariables>("{}");
            Assert.IsNotNull(fromEmpty);
            Assert.IsFalse(fromEmpty.buildDirectMaxLevel);

            defaults.buildDirectMaxLevel = true;
            string json = JsonConvert.SerializeObject(defaults);
            var roundTripped = JsonConvert.DeserializeObject<ScenarioVariables>(json);
            Assert.IsNotNull(roundTripped);
            Assert.IsTrue(roundTripped.buildDirectMaxLevel);
        }

        [Test]
        public void BuildingTypeGetMaxLevelTypeFollowsChainAndGuardsCycles()
        {
            var lv1 = new BuildingType { Id = 32, Name = "市场", level = 1, nextId = 51, durabilityLimit = 500 };
            var lv2 = new BuildingType { Id = 51, Name = "市场 Lv2", level = 2, nextId = 52, durabilityLimit = 800 };
            var lv3 = new BuildingType { Id = 52, Name = "市场 Lv3", level = 3, nextId = 0, durabilityLimit = 1200 };
            var cycA = new BuildingType { Id = 70, Name = "环A", level = 1, nextId = 71, durabilityLimit = 100 };
            var cycB = new BuildingType { Id = 71, Name = "环B", level = 2, nextId = 70, durabilityLimit = 200 };
            scenario.CommonData.BuildingTypes.Add(lv1);
            scenario.CommonData.BuildingTypes.Add(lv2);
            scenario.CommonData.BuildingTypes.Add(lv3);
            scenario.CommonData.BuildingTypes.Add(cycA);
            scenario.CommonData.BuildingTypes.Add(cycB);

            Assert.AreSame(lv3, lv1.GetMaxLevelType(scenario));
            Assert.AreSame(lv3, lv3.GetMaxLevelType(scenario));
            Assert.AreSame(cycB, cycA.GetMaxLevelType(scenario));
            Assert.AreEqual(3, City.MaxLevelOf(lv1));
        }

        [TestCase(true, 52, 1200)]
        [TestCase(false, 32, 500)]
        public void BuildingBuildCompletePromotesToMaxLevelOnlyWhenEnabled(bool enabled, int expectedTypeId, int expectedDurability)
        {
            var lv1 = new BuildingType { Id = 32, Name = "市场", majorType = (byte)BuildingMajorType.Interior, kind = 32, level = 1, nextId = 51, durabilityLimit = 500 };
            var lv2 = new BuildingType { Id = 51, Name = "市场 Lv2", majorType = (byte)BuildingMajorType.Interior, kind = 32, level = 2, nextId = 52, durabilityLimit = 800 };
            var lv3 = new BuildingType { Id = 52, Name = "市场 Lv3", majorType = (byte)BuildingMajorType.Interior, kind = 32, level = 3, nextId = 0, durabilityLimit = 1200 };
            scenario.CommonData.BuildingTypes.Add(lv1);
            scenario.CommonData.BuildingTypes.Add(lv2);
            scenario.CommonData.BuildingTypes.Add(lv3);
            scenario.Variables.buildDirectMaxLevel = enabled;

            var force = new Force { Id = 1, IsAlive = true, Name = "F1" };
            var corps = new Corps { Id = 1, BelongForce = force, IsAlive = true, number = 1 };
            var city = new City { Id = 10, IsAlive = true, BelongCorps = corps, Name = "C1" };
            var builder = new Person { Id = 20, IsAlive = true, Name = "Builder", BelongCity = city, BelongCorps = corps };
            var building = new Building
            {
                Id = 30,
                IsAlive = true,
                BelongForce = force,
                BelongCorps = corps,
                BelongCity = city,
                BuildingType = lv1,
                durability = 1,
                LeftCounter = 1,
                isComplate = false
            };
            builder.missionType = (int)MissionType.PersonBuild;
            builder.missionTarget = building.Id;
            building.Builder.Add(builder);

            int observedTypeId = -1;
            var prev = GameEvent.OnBuildingComplete;
            GameEvent.OnBuildingComplete = (b, builders) => observedTypeId = b.BuildingType.Id;
            try
            {
                building.OnForceTurnStart(scenario);
            }
            finally
            {
                GameEvent.OnBuildingComplete = prev;
            }

            Assert.IsTrue(building.isComplate);
            Assert.AreEqual(expectedTypeId, building.BuildingType.Id);
            Assert.AreEqual(expectedTypeId, building.BuildingTypeId);
            Assert.AreEqual(expectedDurability, building.durability);
            Assert.AreEqual(expectedTypeId, observedTypeId);
            if (enabled)
                Assert.AreEqual(0, building.BuildingType.nextId);
        }

        [Test]
        public void ChangeDurabilityPromotesOnCompletionAndNotOnRepair()
        {
            var lv1 = new BuildingType { Id = 32, Name = "市场", majorType = (byte)BuildingMajorType.Interior, kind = 32, level = 1, nextId = 51, durabilityLimit = 500 };
            var lv2 = new BuildingType { Id = 51, Name = "市场 Lv2", majorType = (byte)BuildingMajorType.Interior, kind = 32, level = 2, nextId = 52, durabilityLimit = 800 };
            var lv3 = new BuildingType { Id = 52, Name = "市场 Lv3", majorType = (byte)BuildingMajorType.Interior, kind = 32, level = 3, nextId = 0, durabilityLimit = 1200 };
            scenario.CommonData.BuildingTypes.Add(lv1);
            scenario.CommonData.BuildingTypes.Add(lv2);
            scenario.CommonData.BuildingTypes.Add(lv3);
            scenario.Variables.buildDirectMaxLevel = true;

            var newBuilding = new Building
            {
                Id = 31,
                IsAlive = true,
                BuildingType = lv1,
                durability = 400,
                isComplate = false
            };
            newBuilding.ChangeDurability(200, null);
            Assert.IsTrue(newBuilding.isComplate);
            Assert.AreEqual(52, newBuilding.BuildingType.Id);
            Assert.AreEqual(52, newBuilding.BuildingTypeId);
            Assert.AreEqual(1200, newBuilding.durability);

            var existingBuilding = new Building
            {
                Id = 32,
                IsAlive = true,
                BuildingType = lv1,
                durability = 200,
                isComplate = true
            };
            existingBuilding.ChangeDurability(500, null);
            Assert.IsTrue(existingBuilding.isComplate);
            Assert.AreEqual(32, existingBuilding.BuildingType.Id);
            Assert.AreEqual(32, existingBuilding.BuildingTypeId);
            Assert.AreEqual(500, existingBuilding.durability);
        }
    }
}
