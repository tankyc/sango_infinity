using System;
using System.Collections.Generic;
using System.Diagnostics;
using Newtonsoft.Json;
using NUnit.Framework;
using Sango.Core;

namespace Sango.Tests.EditMode
{
    public class FormationLearningTests
    {
        static Person Actor(int id, params int[] features)
        {
            var p = new Person { Id = id, IsAlive = true, extra_feature_list = new SangoObjectList<Feature>() };
            foreach (int f in features) p.extra_feature_list.Add(new Feature { Id = f });
            return p;
        }

        [Test]
        public void DefaultAndShippedConfigEnableAdaptivePlanningUnlessPlayerOverrides()
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var config = typeof(AIConfig).GetField("instance", flags);
            var preference = typeof(FormationSync).GetField("mode", flags);
            var oldConfig = config.GetValue(null);
            var oldMode = preference.GetValue(null);
            try
            {
                const string file = "Build/Content/Data/Common/AIConfig.json";
                string json = System.IO.File.ReadAllText(System.IO.File.Exists(file) ? file : "../" + file);
                var shipped = JsonConvert.DeserializeObject<AIConfig>(json);
                var ai = new Force { Id = 1 };
                preference.SetValue(null, 0);
                foreach (var cfg in new[] { new AIConfig(), JsonConvert.DeserializeObject<AIConfig>("{}"), shipped })
                {
                    config.SetValue(null, cfg);
                    Assert.AreEqual("Adaptive", FormationSync.Mode);
                    Assert.IsTrue(FormationSync.Enabled);
                    Assert.IsTrue(CampaignPlanner.Active(ai));
                    Assert.IsTrue(TeamDeployment.Enabled(ai));
                    Assert.IsTrue(cfg.useTeamLookahead);
                }

                preference.SetValue(null, 1);
                Assert.IsFalse(FormationSync.Enabled);
                preference.SetValue(null, 2);
                Assert.IsTrue(FormationSync.Enabled);
                Assert.IsFalse(FormationSync.Adaptive);
                preference.SetValue(null, 0);
                Assert.IsTrue(FormationSync.Adaptive);
            }
            finally
            {
                config.SetValue(null, oldConfig);
                preference.SetValue(null, oldMode);
            }
        }

        [Test]
        public void MissingOrDuplicateMandatorySlotsNeverAcceptFill()
        {
            var team = new TroopTeam { memberPersonIds = new[] {1,2},
                fill = new TroopTeamFill { count = 1, featureIds = new[] {45} } };
            var pool = new List<Person> {Actor(1), null, Actor(3,45)};
            Assert.AreEqual(0,TroopTeamMatcher.Match(team,pool,null).Count);
            team.memberPersonIds = new[] {1,1};
            Assert.AreEqual(0,TroopTeamMatcher.Match(team,pool,null).Count);
            team.memberPersonIds = new[] {1};
            var result = TroopTeamMatcher.Match(team,pool,null);
            Assert.AreEqual(2,result.Count);
            Assert.IsTrue(TroopTeamMatcher.MatchInto(team,pool,null,1,result));
            Assert.AreEqual(1,result.Count);
        }

        [Test]
        public void MixedIdentityBacktracksAndPreservesLeader()
        {
            var team = new TroopTeam { memberPersonIds = new[] {3}, featureIds = new[] {16,17} };
            var pool = new List<Person> {Actor(1,16,17), Actor(2,16), Actor(3,16)};
            Assert.AreEqual(3,team.RequiredMemberCount);
            var result = TroopTeamMatcher.Match(team,pool,null);
            Assert.AreEqual(3,result.Count);
            Assert.AreEqual(3,result[0].Id);
            Assert.AreEqual(2,result[1].Id);
            Assert.AreEqual(1,result[2].Id);
            Assert.IsFalse(TroopTeamMatcher.MatchInto(team,pool,null,2,result));
            team.featureIds = new[] {16,17,18};
            Assert.AreEqual(0,TroopTeamMatcher.Match(team,pool,null).Count);
        }

        [Test]
        public void ExactMatchingAgreesWithExhaustiveAssignment()
        {
            var team = new TroopTeam { featureIds = new[] {1,2,3} };
            var actors = new Person[4,8];
            var ids = new List<int>();
            for (int i = 0; i < 4; i++)
                for (int mask = 0; mask < 8; mask++)
                {
                    ids.Clear();
                    for (int bit = 0; bit < 3; bit++) if ((mask & (1 << bit)) != 0) ids.Add(bit+1);
                    actors[i,mask] = Actor(i+1,ids.ToArray());
                }
            var pool = new List<Person>(4);
            var picked = new List<Person>(3);
            for (int code = 0; code < 4096; code++)
            {
                pool.Clear();
                for (int i = 0; i < 4; i++) pool.Add(actors[i,(code >> (3*i)) & 7]);
                bool valid = false;
                for (int i = 0; i < 4; i++)
                    for (int j = 0; j < 4; j++)
                        for (int k = 0; k < 4; k++)
                            if (i != j && i != k && j != k && (code & (1 << (3*i))) != 0 &&
                                (code & (2 << (3*j))) != 0 && (code & (4 << (3*k))) != 0) valid = true;
                if (TroopTeamMatcher.MatchInto(team,pool,null,3,picked) != valid) Assert.Fail("mask " + code);
            }
        }

        [Test]
        public void ModelRemainsUsableOfflineButRejectsMalformedWeights()
        {
            const long time = 1800000000;
            var weight = new FormationWeight {kind = 2,role = 3,bias = 282,moveBias = -300};
            var m = new FormationModel {schema=1,generated=time,rows=new[] {weight}};
            Assert.IsTrue(m.Valid(time));
            Assert.AreEqual(4,m.Bonus(2,3,false));
            Assert.AreEqual(-4,m.Bonus(2,3,true));
            Assert.AreEqual(0,m.Bonus(2,2,false));
            Assert.IsTrue(m.Valid(time+10L*365*86400));
            Assert.IsFalse(m.Valid(time-600));
            m.generated=0;
            Assert.IsFalse(m.Valid(time));
            m.generated=time;
            m.rows = new[] {weight,weight};
            Assert.IsFalse(m.Valid(time));
            m.rows = new[] {weight};
            weight.bias = 501;
            Assert.IsFalse(m.Valid(time));
            weight.bias = 20;
            weight.kind = -1;
            Assert.IsFalse(m.Valid(time));
        }

        [Test]
        public void ConfirmationUsesIndependentWavesAndForgetsOldEvidence()
        {
            var p = new FormationProfile();
            p.Vote(new AIPlanningState.Encounter { kind=5, last=10 },2);
            p.Vote(new AIPlanningState.Encounter { kind=5, last=10 },2);
            p.Vote(new AIPlanningState.Encounter { kind=5, last=10 },2);
            Assert.AreEqual(0,p.Threat(12));
            p.Vote(new AIPlanningState.Encounter { kind=5, last=11 },1);
            Assert.AreEqual(5,p.Threat(12));
            Assert.AreEqual(0,p.Threat(18));
            p.Clear();
            Assert.AreEqual(0,p.Confidence);
            Assert.AreEqual(0,p.Threat(12));
        }

        [Test]
        public void GainsIncludeLossesAndRequireMultipleWaves()
        {
            var p = new FormationProfile();
            var r = new AIPlanningState.Encounter {kind=2,role=2,points=950};
            for (int i = 0; i < 5; i++) p.Learn(r,3);
            Assert.AreEqual(0,p.Adjustment(2,2,false));
            p.Learn(r,4);
            Assert.Greater(p.Adjustment(2,2,false),0);
            r.points = 0;
            for (int i = 0; i < 8; i++) p.Learn(r,3);
            Assert.AreEqual(0,p.Adjustment(2,2,false));
            Assert.AreEqual(.15,FormationRules.Gain(4,5),1e-6);
            Assert.AreEqual(-.05,FormationRules.Gain(2,5),1e-6);
        }

        [Test]
        public void EncounterOnlyCountsActualDamageAndDoesNotReopen()
        {
            var row = new AIPlanningState.Encounter {eligible=true};
            AIPlanningState.Damage(row,true,2000,-500);
            AIPlanningState.Damage(row,false,1000,500);
            Assert.AreEqual(800,FormationRules.Exchange(row.dealt,row.lost));
            row.closed = true;
            AIPlanningState.Damage(row,true,100,0);
            Assert.AreEqual(2000,row.dealt);
            Assert.AreEqual(500,FormationRules.Exchange(0,0));
        }

        [Test]
        public void AWeakExactTeamMustNotReplaceAStrongerLocalCommander()
        {
            var strong = Actor(1);
            var weak = Actor(2);
            var intellectual = Actor(3);
            strong.command._value = strong.strength._value = 95;
            strong.intelligence._value = 35;
            weak.command._value = weak.strength._value = weak.intelligence._value = 25;
            intellectual.intelligence._value = 100;
            strong.troopsLimitExtra = weak.troopsLimitExtra = intellectual.troopsLimitExtra = 8000;
            var local = new List<Person> {strong,weak};
            var complete = new List<Person> {weak,intellectual};
            var gain = typeof(TeamDeployment).GetMethod("CompletionGain",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var args = new object[] {new TroopType {kind=2}, complete,local,3000};
            Assert.Less((int)gain.Invoke(null,args),0);
            complete[0] = strong;
            Assert.Greater((int)gain.Invoke(null,args),20);
        }

        [Test]
        public void RosterLimitsAndScenarioMatrixAreRespected()
        {
            CollectionAssert.AreEqual(new[] {0,1,2,2,3},Array.ConvertAll(new[] {0,5,6,13,14},FormationRules.Limit));
            var map = new[] {null, new[] {0f,1,1.25f}, new[] {0f,1,1}};
            Assert.AreEqual(.25f,FormationRules.Counter(map,1,2));
            Assert.AreEqual(-.25f,FormationRules.Counter(map,2,1));
            Assert.AreEqual(0,FormationRules.Counter(map,9,2));
            Assert.AreEqual(0,FormationRules.Counter(null,1,2));
        }

        [Test]
        public void RoundTripExcludesNetworkWeightsAndRetainsCooldown()
        {
            var state = new AIPlanningState { model = new FormationModel {schema=1,generated=123}, nextSerial=4 };
            state.moves.Add(new AIPlanningState.Transfer {person=3,destination=9,turn=10,due=12});
            state.moves.Add(new AIPlanningState.Transfer {person=2,demo=true});
            state.encounters.Add(new AIPlanningState.Encounter {serial=4,moved=true,upload="pending"});
            string json = JsonConvert.SerializeObject(state);
            StringAssert.DoesNotContain("generated",json);
            var loaded = JsonConvert.DeserializeObject<AIPlanningState>(json);
            Assert.IsTrue(loaded.Pending(9));
            Assert.IsTrue(loaded.Cooling(3,17,8));
            Assert.IsFalse(loaded.Cooling(3,18,8));
            loaded.ForgetDemonstrations();
            loaded.ForgetUploads();
            Assert.AreEqual(1,loaded.moves.Count);
            Assert.IsFalse(loaded.encounters[0].moved);
            Assert.IsNull(loaded.encounters[0].upload);
        }

        [Test]
        public void DeploymentLearnsOnlyFromAuthorizedOutcomesAndReservesOneTurn()
        {
            var row = new AIPlanningState.Encounter {kind=2,role=2,points=950,moved=true};
            var p = new FormationProfile();
            for (int i = 0; i < 6; i++) p.Learn(row,3+i%2);
            Assert.AreEqual(0,p.Adjustment(2,2,true));
            for (int i = 0; i < 6; i++) p.Learn(row,3+i%2,true);
            Assert.Greater(p.Adjustment(2,2,true),0);
            var state = new AIPlanningState();
            var movement = new AIPlanningState.Transfer {owner=1,destination=8,ready=12,team=new TroopTeam()};
            state.moves.Add(movement);
            Assert.IsNull(state.ReservedTeam(1,8,11));
            Assert.IsNull(state.ReservedTeam(2,8,12));
            Assert.AreSame(movement.team,state.ReservedTeam(1,8,12));
            Assert.IsNull(state.ReservedTeam(1,8,13));
        }

        [Test]
        public void RefundUsesOriginalOwnerAndActualTechniqueDebitOnlyOnce()
        {
            var force = new Force { Id=8 };
            var city = new City { Id=4, BelongCorps = new Corps {BelongForce=force} };
            var receipt = new FormationReceipt {city=4,owner=8,technique=16};
            receipt.Refund(new City {Id=4,BelongCorps=new Corps {BelongForce=new Force {Id=9}}});
            Assert.AreEqual(0,force.TechniquePoint);
            receipt.Refund(city);
            receipt.Refund(city);
            Assert.AreEqual(16,force.TechniquePoint);
        }

        // Use a real Scenario and the same singletons used by the battle and transfer callbacks.
        sealed class AuditWorld : IDisposable
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            readonly List<Action> restore = new List<Action>();
            public readonly Scenario scenario = new Scenario();
            public readonly AIConfig cfg = new AIConfig { useTeamLookahead = false };
            public readonly RecommendedTroopTeams library = new RecommendedTroopTeams();
            public readonly Corps corps = new Corps { number = 1, BelongForce = new Force { Id = 3 } };
            public readonly City home, front;

            void Replace(Type type, string name, object value)
            {
                var field = type.GetField(name, Flags);
                var before = field.GetValue(null);
                restore.Add(() => field.SetValue(null, before));
                field.SetValue(null, value);
            }

            public AuditWorld()
            {
                var previous = Scenario.Cur;
                var current = typeof(Scenario).GetProperty("Cur");
                restore.Add(() => current.SetValue(null,previous));
                typeof(Scenario).GetProperty("Info").SetValue(scenario,new ScenarioInfo { turnCount = 10 });
                typeof(Scenario).GetProperty("Variables").SetValue(scenario,new ScenarioVariables());
                typeof(Scenario).GetProperty("CommonData").SetValue(scenario,new ScenarioCommonData());
                current.SetValue(null,scenario);
                Replace(typeof(AIConfig),"instance",cfg);
                Replace(typeof(RecommendedTroopTeams),"instance",library);
                Replace(typeof(FormationSync),"mode",0);
                Replace(typeof(FormationSync),"demonstrate",true);
                Replace(typeof(FormationSync),"share",false);
                Replace(typeof(FormationSync),"download",false);
                home = MakeCity(1);
                front = MakeCity(2);
            }

            public void SetFlag(Type type,string name,bool value) => Replace(type,name,value);

            City MakeCity(int id)
            {
                var c = new City { Id=id, IsAlive=true, BelongCorps=corps, troops=20000, food=30000, gold=10000,
                    BuildingType=new BuildingType { Id=1, kind=(int)BuildingKindType.City } };
                scenario.citySet.Add(c);
                return c;
            }

            public Person At(City city, int id)
            {
                var p = Actor(id);
                p.SetStateNormal();
                p.troopsLimitExtra = 8000;
                p.BelongCorps = city.BelongCorps;
                p.BelongCity = p.CurrentCity = city;
                city.freePersons.Add(p);
                scenario.personSet.Add(p);
                return p;
            }

            public void Dispose()
            {
                TeamPlanner.Reset();
                for (int i = restore.Count - 1; i >= 0; i--) restore[i]();
            }
        }

        [Test]
        public void LongPlayerTransferSurvivesWhileMissionIsStillInProgress()
        {
            using var w = new AuditWorld();
            w.corps.BelongForce.IsPlayer = true;
            Person actor = w.At(w.home,1);
            actor.missionType = (int)MissionType.PersonReturn;
            actor.missionTarget = w.front.Id;
            var state = AIPlanningState.Of(w.scenario);
            state.TrackMove(actor,w.front,true);
            for (int i = 0; i < 9; i++)
            {
                state.EndTurn(w.scenario);
                w.scenario.Info.turnCount++;
            }
            Assert.AreEqual(1,state.moves.Count);
            actor.missionType = 0;
            actor.CurrentCity = actor.BelongCity = w.front;
            state.EndTurn(w.scenario);
            Assert.AreEqual(w.scenario.TurnCount + 1,state.moves[0].ready);
        }

        [Test]
        public void BattlefieldChoosesDefensiveFrontInsteadOfRecruitingCity()
        {
            using var w = new AuditWorld();
            var ai = new Troop { Leader=w.At(w.home,1), troops=4000, LandTroopType=new TroopType { Id=2, kind=2 } };
            var player = Actor(2);
            player.BelongCorps = new Corps { number=1, BelongForce=new Force { Id=5, IsPlayer=true } };
            var enemy = new Troop { Leader=player, troops=4000, LandTroopType=new TroopType { Id=5, kind=5 } };
            var cell = new Cell();
            typeof(Cell).GetProperty("BelongCity").SetValue(cell,w.front);
            enemy.cell = ai.cell = cell;
            var row = AIPlanningState.Contact(enemy,ai,out bool attacks);
            Assert.IsTrue(attacks);
            Assert.IsNotNull(row);
            Assert.AreEqual(w.front.Id,row.home);
            Assert.AreSame(row,AIPlanningState.Contact(ai,enemy,out _));
            Assert.AreEqual(1,w.scenario.aiPlanning.encounters.Count);
        }

        [Test]
        public void ConfirmedPlayerSwitchChangesTheActualCounterPick()
        {
            using var w = new AuditWorld();
            w.cfg.aiFormationTemplates = null;
            var ai = new Troop { Leader=w.At(w.home,1), troops=4000, LandTroopType=new TroopType { Id=2, kind=2 } };
            var player = Actor(2);
            player.BelongCorps = new Corps { number=1, BelongForce=new Force { Id=5, IsPlayer=true } };
            var cell = new Cell();
            typeof(Cell).GetProperty("BelongCity").SetValue(cell,w.home);
            ai.cell = cell;
            var types = new List<TroopType> {
                new TroopType { Id=2,kind=2,isLand=true,isFight=true },
                new TroopType { Id=3,kind=3,isLand=true,isFight=true } };
            int Pick() => TeamPlanner.Rank(w.home,w.scenario,types,FormationTask.Defend,3000,0,0,1,false).type.kind;
            void Wave(int kind, int count)
            {
                for (int i=0; i<count; i++)
                {
                    var enemy = new Troop { Leader=player, troops=4000, cell=cell,
                        LandTroopType=new TroopType { Id=kind, kind=kind } };
                    Assert.IsNotNull(AIPlanningState.Contact(enemy,ai,out _));
                }
                w.scenario.aiPlanning.EndTurn(w.scenario);
                w.scenario.Info.turnCount++;
            }
            Assert.AreEqual(2,Pick());
            Wave(4,2);
            Assert.AreEqual(2,Pick());
            Wave(4,1);
            Assert.AreEqual(3,Pick()); // halberds against repeated crossbows
            Wave(5,3);
            Wave(5,2);
            Assert.AreEqual(2,Pick()); // spears against cavalry
            Assert.AreEqual(8,w.scenario.aiPlanning.encounters.Count);
        }

        [Test]
        public void SuccessfulPlayerOutcomesChangeRankingWithoutALocalThreatOrTemplate()
        {
            using var w = new AuditWorld();
            w.cfg.aiFormationTemplates = null;
            w.At(w.home,1);
            var types = new List<TroopType> {
                new TroopType { Id=2,kind=2,isLand=true,isFight=true },
                new TroopType { Id=3,kind=3,isLand=true,isFight=true } };
            int Pick() => TeamPlanner.Rank(w.home,w.scenario,types,FormationTask.Defend,3000,0,0,1,false).type.kind;
            var state = AIPlanningState.Of(w.scenario);
            for (int i=0; i<5; i++)
            {
                var row = new AIPlanningState.Encounter { observer=3, enemy=5, home=0, kind=3,
                    role=1, first=7+i%2, last=8, eligible=true, serial=i+1 };
                AIPlanningState.Damage(row,true,4000,2000);
                state.encounters.Add(row);
            }
            Assert.AreEqual(2,Pick());
            state.EndTurn(w.scenario);
            w.scenario.Info.turnCount++;
            Assert.AreEqual(5,state.settled);
            Assert.AreEqual(3,Pick());
            w.scenario.Info.turnCount+=12;
            Assert.AreEqual(2,Pick());
        }

        [Test]
        public void LearnedDeputyUsesOwnOfficersAndSkipsAnAlreadyFilledRole()
        {
            using var w = new AuditWorld();
            var leader = w.At(w.front,51);
            leader.command._value=90;
            leader.intelligence._value=30;
            var deputy = w.At(w.home,72);
            deputy.intelligence._value=95;
            w.scenario.CommonData.TroopTypes.Add(new TroopType { Id=902, kind=2, isLand=true, isFight=true });
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var pool = (List<Person>)typeof(TeamDeployment).GetField("pool",flags).GetValue(null);
            var profile = (FormationProfile)typeof(TeamDeployment).GetField("profile",flags).GetValue(null);
            var select = typeof(TeamDeployment).GetMethod("TryRole",flags);
            object[] args = {w.front,w.scenario,deputy,0,null,0};
            TeamDeployment.Clear();
            try
            {
                pool.Add(leader);
                Assert.IsFalse((bool)select.Invoke(null,args));
                var row = new AIPlanningState.Encounter { kind=2,role=2,points=970,moved=true };
                for (int i=0; i<5; i++) profile.Learn(row,3+i%2,true);
                Assert.IsTrue((bool)select.Invoke(null,args));
                var team = (TroopTeam)args[4];
                CollectionAssert.AreEqual(new[]{51,72},team.memberPersonIds);
                Assert.AreEqual(902,team.troopTypeId);
                var local = w.At(w.front,89);
                local.intelligence._value=96;
                pool.Add(local);
                Assert.IsFalse((bool)select.Invoke(null,args));
            }
            finally { TeamDeployment.Clear(); }
        }

        [Test]
        public void MissingDeputiesDoNotCrowdOutAvailableTemplates()
        {
            using var w = new AuditWorld();
            for (int i=1; i<=6; i++) w.At(w.home,i);
            for (int i=0; i<12; i++)
                w.library.teams.Add(new TroopTeam {memberPersonIds=new[] {1,100+i},troopTypeId=2});
            w.library.teams.Add(new TroopTeam { memberPersonIds=new[] {1,2}, troopTypeId=2, minTroops=3000 });
            var types = new List<TroopType> {new TroopType { Id=2,kind=2,isLand=true,isFight=true }};
            var pick = TeamPlanner.Rank(w.home,w.scenario,types,FormationTask.Defend,3000,0,0,1,false);
            Assert.AreEqual(3000,pick.minimum);
            Assert.AreEqual(2,pick.b?.Id);
        }

        [Test]
        public void SparseTypeIdsStillSelectAnAvailableBoat()
        {
            using var w = new AuditWorld();
            var boat = new TroopType { Id=901, kind=6, isLand=false, isFight=true };
            w.scenario.CommonData.TroopTypes.Add(boat);
            var select = typeof(CityAI).GetMethod("PickWaterTroopType",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.AreSame(boat,select.Invoke(null,new object[] {w.scenario,w.home,6000,null,0}));
        }

        [Test]
        public void UnaffordableFavoriteDoesNotPreventAFeasibleDefense()
        {
            using var w = new AuditWorld();
            w.At(w.home,1);
            w.home.food = 9000;
            w.scenario.Variables.baseFoodCostInTroop = 0.1f;
            w.library.teams.Add(new TroopTeam {memberPersonIds=new[]{1},troopTypeId=2,minTroops=3000});
            var types = w.scenario.CommonData.TroopTypes;
            types.Add(new TroopType { Id=901,kind=6,isLand=false,isFight=true });
            types.Add(new TroopType { Id=2,kind=2,isLand=true,isFight=true,costFood=1 });
            types.Add(new TroopType { Id=3,kind=3,isLand=true,isFight=true });
            var troop = CityAI.AIMakeTroop(w.home,20,false,w.scenario);
            Assert.IsNotNull(troop);
            Assert.AreEqual(3,troop.LandTroopType.Id);
            Assert.AreEqual(12000,w.home.troops);
            Assert.AreEqual(2600,w.home.food);
        }

        [Test]
        public void InvalidatedTransferImmediatelyReleasesReservation()
        {
            using var w = new AuditWorld();
            var actor = w.At(w.home,1);
            actor.missionType = (int)MissionType.PersonTransform;
            actor.missionTarget = w.front.Id;
            actor.missionCounter = 3;
            var state = AIPlanningState.Of(w.scenario);
            state.TrackMove(actor,w.front,false);
            actor.missionType = 0;
            state.EndTurn(w.scenario);
            Assert.IsFalse(state.Pending(w.front.Id));
            Assert.AreEqual(0,state.arrived);
        }

        [Test]
        public void OnlyAnAcknowledgedBatchLeavesTheQueueBeforeRetryLimit()
        {
            foreach (string bad in new[] { null, "", "{}", "{\"error\":\"offline\"}", "{",
                "{\"schema\":1,\"accepted\":-1}", "{\"schema\":1,\"accepted\":2}",
                "{\"schema\":2,\"accepted\":1}", "{\"schema\":1,\"accepted\":\"1\"}",
                "{\"schema\":1,\"accepted\":1,\"accepted\":0}" })
            {
                var q = new FormationOutbox();
                q.Add(new FormationSample { id="a" });
                q.Prepare();
                q.Complete(q.Epoch,bad);
                Assert.AreEqual(1,q.Failures,bad);
                Assert.AreEqual("a",q.Prepare().rows[0].id);
                q.Complete(q.Epoch,"{\"schema\":1,\"accepted\":0}");
                Assert.IsNull(q.Prepare());
            }
        }

        [Test]
        public void FailedBatchCannotDiscardNewerRows()
        {
            var q = new FormationOutbox();
            q.Add(new FormationSample { id="a" });
            q.Prepare();
            q.Add(new FormationSample { id="b" });
            for (int i=0; i<4; i++)
            {
                Assert.AreEqual(1,q.Prepare().rows.Count);
                q.Complete(q.Epoch,null);
            }
            Assert.AreEqual(0,q.Failures);
            Assert.AreEqual("b",q.Prepare().rows[0].id);
            q.Complete(q.Epoch,"{\"schema\":1,\"accepted\":1}");
            Assert.IsNull(q.Prepare());
        }

        [Test]
        public void RevocationScrubsQueuedMovementAndInvalidatesInflightAcknowledgements()
        {
            var q = new FormationOutbox();
            int original = q.Epoch;
            q.Add(new FormationSample { moved=1 });
            Assert.AreEqual(1,q.Prepare().rows[0].moved);
            q.Add(new FormationSample { moved=1 });
            q.Revoke(false);
            Assert.AreEqual(2,q.Prepare().rows.Count);
            q.Complete(original,"{\"schema\":1,\"accepted\":1}");
            Assert.AreEqual(2,q.Prepare().rows.Count);
            foreach (var row in q.Prepare().rows) Assert.AreEqual(0,row.moved);
            q.Revoke(true);
            Assert.IsNull(q.Prepare());
        }

        [Test]
        public void V2RuleKeyIgnoresInsertionOrderButSeparatesDifferentTroopBalance()
        {
            using var w=new AuditWorld();
            var second=new Scenario();
            typeof(Scenario).GetProperty("CommonData").SetValue(second,new ScenarioCommonData());
            typeof(Scenario).GetProperty("Variables").SetValue(second,new ScenarioVariables());
            foreach(int id in new[]{2,3})
                w.scenario.CommonData.TroopTypes.Add(new TroopType{Id=id,kind=id,atk=95});
            foreach(int id in new[]{3,2})
                second.CommonData.TroopTypes.Add(new TroopType{Id=id,kind=id,atk=95});
            string key=FormationRuleset.Key(w.scenario);
            Assert.AreEqual(key,FormationRuleset.Key(second));
            second.CommonData.TroopTypes.Get(2).atk++;
            Assert.AreNotEqual(key,FormationRuleset.Key(second));
        }

        [Test]
        public void UploadDefaultsAreOnAndSavedOptOutWinsOnRestart()
        {
            using var w=new AuditWorld();
            w.SetFlag(typeof(FormationSync),"extended",false);
            var prefs=new Dictionary<string,int>();
            int Read(string key,int fallback) => prefs.TryGetValue(key,out int v)?v:fallback;
            FormationSync.ReadSettings(Read);
            Assert.IsTrue(FormationSync.Share);
            Assert.IsTrue(FormationSync.Extended);
            Assert.IsTrue(FormationSync.DownloadEnabled);
            Assert.IsFalse(FormationSync.Demonstrate);
            prefs["AI.Share"]=0;
            FormationSync.ReadSettings(Read);
            Assert.IsFalse(FormationSync.Share);
            Assert.IsFalse(FormationSync.Extended);
            prefs["AI.Share"]=1;
            prefs["AI.Extended"]=0;
            prefs["AI.Download"]=0;
            FormationSync.ReadSettings(Read);
            Assert.IsTrue(FormationSync.Share);
            Assert.IsFalse(FormationSync.Extended);
            Assert.IsFalse(FormationSync.DownloadEnabled);
        }

        [Test]
        public void EmptyAndStaleResponsesCannotReplacePreviouslyLearnedWeights()
        {
            using var w=new AuditWorld();
            var weights=new[] {new FormationWeight{kind=2,role=2,bias=160}};
            var prior=new FormationModel {schema=1,generated=100,rows=weights};
            var newer=new FormationModel {schema=1,generated=150,rows=Array.Empty<FormationWeight>()};
            const long now=1800000000L;
            Assert.IsFalse(FormationSync.DownloadEnabled);
            Assert.AreEqual(4,FormationSync.Bonus(prior,2,2,false));
            Assert.IsFalse(FormationSync.CanReplace(prior,newer,now));
            newer.rows=weights;
            Assert.IsTrue(FormationSync.CanReplace(prior,newer,now));
            Assert.IsFalse(FormationSync.CanReplace(newer,prior,now));
            const string rules="0123456789abcdef", other="1111111111111111";
            Assert.AreNotEqual(FormationSync.BookKey(rules),FormationSync.BookKey(other));
            var rows=new[]{new FormationPattern{kind=3,role=2,n=12,bias=80}};
            var old=new FormationBook {schema=2,version=9,revision=10,rules=rules,generated=100,rows=rows};
            var next=new FormationBook {schema=2,version=7,revision=11,rules=rules,generated=150,rows=Array.Empty<FormationPattern>()};
            Assert.IsFalse(FormationSync.CanReplace(old,next,rules,now));
            next.rows=rows;
            Assert.IsTrue(FormationSync.CanReplace(old,next,rules,now)); // intentional non-empty rollback
            Assert.IsFalse(FormationSync.CanReplace(old,next,other,now));
            next.revision=9;
            Assert.IsFalse(FormationSync.CanReplace(old,next,rules,now));
        }

        [Test]
        public void V2RejectsMixedRulesDuplicatesInflatedBotsAndInvalidMoves()
        {
            const string key="0123456789abcdef";
            var row=new FormationPattern { kind=2,role=2,n=12,bias=120 };
            var model=new FormationBook {schema=2,rules=key,version=1,revision=1,generated=2000000,rows=new[]{row}};
            Assert.IsTrue(model.Validate(key,2000000));
            Assert.IsFalse(model.Validate("fedcba9876543210",2000000));
            Assert.IsTrue(model.Validate(key,2000000+10L*365*86400));
            Assert.IsFalse(model.Validate(key,2000000-600));
            model.rows=new[]{row,row};
            Assert.IsFalse(model.Validate(key,2000000));
            model.rows=new[]{row};
            row.moveBias=120;
            Assert.IsFalse(model.Validate(key,2000000));
            row.moveBias=0;
            row.bot=1;row.n=24;
            Assert.IsFalse(model.Validate(key,2000000));
            row.bias=40;
            Assert.IsTrue(model.Validate(key,2000000));
            Assert.AreEqual(1,model.Bonus(2,2,false,0,0,0,null,null,null,0,0));
            Assert.IsFalse(FormationOutbox.Acknowledged("{\"schema\":1,\"accepted\":1}",1,2));
            Assert.IsTrue(FormationOutbox.Acknowledged("{\"schema\":2,\"accepted\":0}",1,2));
        }

        [Test]
        public void V2ContextDoesNotStackAndHumanEvidenceBeatsBotPatterns()
        {
            const string key="0123456789abcdef";
            var book=new FormationBook{schema=2,rules=key,version=2,revision=4,generated=1000,rows=new[]{
                new FormationPattern {kind=3,role=2,n=26,bias=-80,bot=0},
                new FormationPattern {kind=3,role=2,n=24,bias=40,bot=1,task=1,enemy=5,terrain=2},
                new FormationPattern {kind=3,role=2,n=12,bias=120,moves=12,moveBias=160,task=2,enemy=5,terrain=1}
            }};
            Assert.IsTrue(book.Validate(key,1000));
            Assert.AreEqual(-2,book.Bonus(3,2,false,1,5,2,null,null,null,0,0));
            Assert.AreEqual(3,book.Bonus(3,2,false,2,5,1,null,null,null,0,0));
            Assert.AreEqual(4,book.Bonus(3,2,true,2,5,1,null,null,null,0,0));
            Assert.AreEqual(0,book.Bonus(3,2,true,2,4,1,null,null,null,0,0));
        }

        [Test]
        public void V2SkillPrototypeFindsAnOtherwiseUnselectedDeputy()
        {
            using var w=new AuditWorld();
            w.cfg.aiFormationTemplates=null;
            Person leader=w.At(w.home,1);
            leader.command._value=99; leader.strength._value=90;leader.intelligence._value=25;
            leader.extra_feature_list.Add(new Feature {Id=45,kind=(int)FeatureKindType.TroopAttack});
            var first=w.At(w.home,2);first.intelligence._value=90;
            var learned=w.At(w.home,3);learned.intelligence._value=89;
            learned.extra_feature_list.Add(new Feature {Id=63,kind=(int)FeatureKindType.TroopStrategy});
            for(int i=4;i<=6;i++)w.At(w.home,i);
            var types=new List<TroopType>{new TroopType{kind=2,Id=2,isLand=true,isFight=true}};
            Person Pick()=>TeamPlanner.Rank(w.home,w.scenario,types,FormationTask.Defend,3000,0,0,1,false).b;
            Assert.AreSame(first,Pick());
            var state=AIPlanningState.Of(w.scenario);
            string rules=state.Rules(w.scenario);
            var book=new FormationBook {schema=2,rules=rules,version=2,revision=2,generated=1000,rows=new[]{
                new FormationPattern {kind=2,role=2,n=12,f1=45,f2=63,bias=160}
            }};
            Assert.IsTrue(book.Validate(rules,1000));
            w.SetFlag(typeof(FormationSync),"download",true);
            state.book=book;
            Assert.AreSame(learned,Pick());
            w.SetFlag(typeof(FormationSync),"download",false);
            Assert.AreSame(learned,Pick());
            w.SetFlag(typeof(ScenarioTestDriver),"<IsRunning>k__BackingField",true);
            Assert.AreSame(first,Pick());
            Assert.IsFalse(JsonConvert.SerializeObject(state).Contains("\"f1\""));
        }

        [Test]
        public void V2SelfplayTracksBothSidesAndTerminalDamageAfterFirstThreeTurns()
        {
            using var w=new AuditWorld();
            var p=Actor(2);
            p.BelongCorps=new Corps {number=1,BelongForce=new Force{Id=9}};
            var a=new Troop {Leader=w.At(w.home,1),troops=4000,LandTroopType=new TroopType{Id=2,kind=2}};
            var b=new Troop {Leader=p,troops=4000,LandTroopType=new TroopType{Id=5,kind=5}};
            BattleLearning.Before(a,b,out var left,out var right);
            Assert.IsNull(left); Assert.IsNull(right);
            w.SetFlag(typeof(ScenarioTestDriver),"<IsRunning>k__BackingField",true);
            BattleLearning.StartSimulation(true);
            try
            {
                BattleLearning.Before(a,b,out left,out right);
                Assert.IsNotNull(left);Assert.IsNotNull(right);
                BattleLearning.Damage(left,right,4000,3500);
                var state=w.scenario.aiPlanning;
                w.scenario.Info.turnCount+=4;
                state.battles.Removed(a,true);
                BattleLearning.Damage(right,left,4000,2000);
                state.EndTurn(w.scenario);
                state.battles.Removed(b,false);
                state.EndTurn(w.scenario);
                var batch=BattleLearning.FinishSimulation();
                Assert.AreEqual(2,batch.rows.Count);
                var lost=batch.rows.Find(r=>r.kind==2);
                Assert.AreEqual(1000,lost.early);
                Assert.AreEqual(200,lost.score);
                Assert.AreEqual(2,lost.outcome);
                Assert.AreEqual(5,lost.duration);
                Assert.AreEqual(16,batch.rules.Length);
                Assert.IsFalse(FormationSync.Share);
            }
            finally { BattleLearning.FinishSimulation(); }
        }

        [Test]
        public void V2RequiresSeparateConsentAndWithdrawalClearsMovement()
        {
            using var w=new AuditWorld();
            w.corps.BelongForce.IsPlayer=true;
            var a=new Troop {Leader=w.At(w.home,1),troops=4000,LandTroopType=new TroopType {Id=2,kind=2}};
            var p=Actor(2);
            p.BelongCorps=new Corps {number=1,BelongForce=new Force{Id=9}};
            var b=new Troop {Leader=p,troops=4000,LandTroopType=new TroopType{Id=5,kind=5}};
            w.SetFlag(typeof(FormationSync),"share",true);
            w.SetFlag(typeof(FormationSync),"extended",false);
            AIPlanningState.PlayerSortie(a);
            w.SetFlag(typeof(FormationSync),"extended",true);
            BattleLearning.Before(a,b,out var trace,out _);
            Assert.IsNull(trace);
            AIPlanningState.PlayerSortie(a);
            var state=AIPlanningState.Of(w.scenario);
            state.moves.Add(new AIPlanningState.Transfer{owner=3,person=1,origin=1,destination=1,ready=9,demo=true});
            BattleLearning.Before(a,b,out trace,out _);
            Assert.IsNotNull(trace);
            Assert.AreEqual(1,trace.row.moved);
            state.battles.Revoke(false);
            Assert.AreEqual(0,trace.row.origin+trace.row.moved+trace.row.destination+trace.row.lead);
            state.battles.Revoke(true);
            BattleLearning.Before(a,b,out trace,out _);
            Assert.IsNull(trace);
        }

        [Test]
        public void RealRankerKeepsInputOrderAndRespectsSixPersonBoundary() => RankerFixture(false);

        [Test, Explicit("独立评分微基准，关闭分析器后单独运行")]
        public void MeasureFormationRanking() => RankerFixture(true);

        [Test, Explicit("启用 150 项跨局学习权重的编队微基准")]
        public void MeasureV2FormationRanking() => RankerFixture(true,true);

        static void RankerFixture(bool benchmark,bool patterns=false)
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var config = typeof(AIConfig).GetField("instance",flags);
            var library = typeof(RecommendedTroopTeams).GetField("instance",flags);
            var oldConfig = config.GetValue(null);
            var oldLibrary = library.GetValue(null);
            var download=typeof(FormationSync).GetField("download",flags);
            var preference=typeof(FormationSync).GetField("mode",flags);
            var oldPreference=preference.GetValue(null);
            var oldDownload=download.GetValue(null);
            try
            {
                preference.SetValue(null,0);
                download.SetValue(null,false);
                config.SetValue(null,new AIConfig { aiPlanningMode="Templates", useTeamLookahead=false });
                var t = new TroopTeam { memberPersonIds=new[] {1,2}, troopTypeId=2, minTroops=3000 };
                library.SetValue(null,new RecommendedTroopTeams {teams=new List<TroopTeam> {t}});
                var city = new City { Id=1, troops=20000, food=30000, gold=10000,
                    BuildingType=new BuildingType { Id=1,kind=(int)BuildingKindType.City },
                    BelongCorps=new Corps { BelongForce=new Force { Id=1 } } };
                var scenario = new Scenario();
                typeof(Scenario).GetProperty("Variables").SetValue(scenario,new ScenarioVariables());
                typeof(Scenario).GetProperty("Info").SetValue(scenario,new ScenarioInfo {turnCount=10});
                var types = new List<TroopType> {new TroopType { Id=2,kind=2,isFight=true,isLand=true }};
                for (int i = 1; i <= 6; i++)
                {
                    var member = Actor(i);
                    member.SetStateNormal();
                    member.BelongCorps = city.BelongCorps;
                    member.BelongCity = member.CurrentCity = city;
                    member.troopsLimitExtra = 8000;
                    member.command._value = i == 1 ? 100 : 50;
                    member.strength._value = i == 1 ? 95 : 50;
                    member.intelligence._value = i == 2 ? 95 : 50;
                    city.freePersons.Add(member);
                }
                var pick = TeamPlanner.Rank(city,scenario,types,FormationTask.Defend,3000,0,0,1,false);
                Assert.AreEqual(1,pick.a?.Id);
                Assert.AreEqual(2,pick.b?.Id);
                Assert.AreEqual(3000,pick.minimum);
                Assert.AreEqual(6,city.freePersons.Count);
                for (int i = 1; i <= 6; i++) Assert.AreEqual(i,city.freePersons[i-1].Id);
                if (benchmark)
                {
                    typeof(Scenario).GetProperty("CommonData").SetValue(scenario,new ScenarioCommonData());
                    scenario.CommonData.TroopTypes.Add(new TroopType { Id=901,kind=6,isLand=false,isFight=true });
                    scenario.Variables.baseFoodCostInTroop = 0.1f;
                    for (int i = 7; i <= 24; i++)
                    {
                        var m = Actor(i);
                        m.SetStateNormal(); m.BelongCorps = city.BelongCorps; m.BelongCity = m.CurrentCity = city;
                        m.troopsLimitExtra=8000;
                        m.command._value = 60+i%15; m.strength._value = 60+i%5; m.intelligence._value = 60+i%8;
                        city.freePersons.Add(m);
                    }
                    for (int i = 3; i <= 5; i++) types.Add(new TroopType { Id=i,kind=i,isFight=true,isLand=true });
                    const int N = 3000;
                    var ticks = new long[N];
                    var gc = (Func<long>) Delegate.CreateDelegate(typeof(Func<long>),typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread"));
                    var cfg = (AIConfig)config.GetValue(null);
                    cfg.aiPlanningMode = "Adaptive";
                    cfg.useTeamLookahead = true;
                    if(patterns)
                    {
                        var state=AIPlanningState.Of(scenario);
                        var entries=new List<FormationPattern>();
                        for(int i=0;i<30;i++) entries.Add(new FormationPattern{
                            kind=i/6+1,role=i%6+1,bias=80,n=40 });
                        for(int i=0;i<60;i++)
                        {
                            entries.Add(new FormationPattern { kind=2+i%4,role=2,f1=100+i,f2=300+i,n=20,bias=120 });
                            entries.Add(new FormationPattern { kind=2+i%4,role=2,task=i/4%5+1,terrain=i/20+1,enemy=5,n=20,bias=120 });
                        }
                        var book=new FormationBook {schema=2,version=1,revision=1,rules="0123456789abcdef",rows=entries.ToArray(),generated=1000};
                        Assert.IsTrue(book.Validate(book.rules,1000));
                        state.book=book;
                        download.SetValue(null,true);
                    }
                    foreach (int size in new[] { 0,200,1000 })
                    {
                        var list = RecommendedTroopTeams.All;
                        list.Clear();
                        for (int k=0;k<size;k++)
                            list.Add(new TroopTeam { memberPersonIds=new[]{1+k%300,2+(k*7)%100}, troopTypeId=2+k%4, minTroops=3000 });
                        for(int run = -100; run<N; run++) {
                            long t0=Stopwatch.GetTimestamp();
                            var candidate = TeamPlanner.Rank(city,scenario,types,FormationTask.Defend,3000,0,0,1,false,20);
                            if(run>=0) ticks[run]=Stopwatch.GetTimestamp()-t0;
                            if (candidate.a == null) Assert.Fail("No feasible team in benchmark");
                        }
                        long before=gc();
                        for(int i=0; i<N; i++) TeamPlanner.Rank(city,scenario,types,FormationTask.Defend,3000,0,0,1,false,20);
                        long allocated = gc()-before;
                        Array.Sort(ticks);
                        double ms = 1000.0 / Stopwatch.Frequency;
                        Console.WriteLine($"V2={patterns} Templates={size} samples={N} p95={ticks[2849]*ms} p99={ticks[2969]*ms} bytes={allocated}");
                        Assert.AreEqual(0,allocated);
                    }
                    return;
                }
                city.freePersons.RemoveAt(5);
                var one = TeamPlanner.Rank(city,scenario,types,FormationTask.Defend,3000,0,0,1,false);
                Assert.AreEqual(1,one.Count);
                Assert.AreEqual(20000,city.troops);
            }
            finally
            {
                TeamPlanner.Reset();
                download.SetValue(null,oldDownload);
                preference.SetValue(null,oldPreference);
                config.SetValue(null,oldConfig);
                library.SetValue(null,oldLibrary);
            }
        }

        [Test]
        public void CampaignReservesTheThreatenedCityAndReleasesItAfterEvidenceExpires()
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var config = typeof(AIConfig).GetField("instance",flags);
            var preference = typeof(FormationSync).GetField("mode",flags);
            var oldConfig = config.GetValue(null);
            var oldMode = preference.GetValue(null);
            try
            {
                preference.SetValue(null,0);
                config.SetValue(null,new AIConfig {aiPlanningMode="Adaptive",useFrontPlanner=true});
                var s = new Scenario();
                var info = new ScenarioInfo {turnCount=100};
                typeof(Scenario).GetProperty("Variables").SetValue(s,new ScenarioVariables {AIAttackProtectedCount=0});
                typeof(Scenario).GetProperty("Info").SetValue(s,info);
                var force = new Force {Id=3};
                var cityType = new BuildingType {Id=1,kind=(int)BuildingKindType.City};
                var home = new City {Id=1,IsAlive=true,troops=40000,food=80000,BuildingType=cityType,
                    BelongCorps=new Corps {BelongForce=force}};
                var empty = new City {Id=2,IsAlive=true,BuildingType=cityType};
                s.citySet.Add(home);
                s.citySet.Add(empty);
                home.NeighborList.Add(empty);
                var order = new FrontOrder { DoctrineParams=new CorpsDoctrine { Aggression=50, TargetSwitchGain=12 } };
                var own = new List<City> {home};
                var state = AIPlanningState.Of(s);
                for (int i = 0; i < 3; i++)
                    state.encounters.Add(new AIPlanningState.Encounter { observer=3,enemy=4,home=1,kind=5,
                        first=98+i%2,last=99,serial=i+1,eligible=true, lost=100, dealt=400,role=1 });
                CampaignPlanner.Plan(force,s,own,order);
                Assert.IsTrue(CampaignPlanner.Hold(home,s));
                Assert.IsFalse(CampaignPlanner.Allows(home,2,s));
                Assert.AreEqual(0,order.PrimaryTargetCityId);
                state.EndTurn(s);
                Assert.AreEqual(2,state.settled);
                info.turnCount=101;
                state.EndTurn(s);
                Assert.AreEqual(3,state.settled);
                info.turnCount=108;
                state.EndTurn(s);
                CampaignPlanner.Plan(force,s,own,order);
                Assert.AreEqual(3,state.settled);
                Assert.IsFalse(CampaignPlanner.Hold(home,s));
                Assert.AreEqual(2,order.PrimaryTargetCityId);
                Assert.IsTrue(CampaignPlanner.Allows(home,2,s));
            }
            finally { config.SetValue(null,oldConfig); preference.SetValue(null,oldMode); }
        }

        [Test]
        public void DiagnosticsUseFullWindowAndConservativeOverflow()
        {
            var phase = AIDiagPhase.FormationRank;
            AIDiagnostics.ResetLifetime();
            for (int i = 0; i < 99; i++) AIDiagnostics.Record(phase, Stopwatch.Frequency/1000);
            AIDiagnostics.Record(phase, Stopwatch.Frequency);
            Assert.AreEqual(1,AIDiagnostics.Percentile(phase,99));
            Assert.AreEqual(1,AIDiagnostics.Overflow(phase));
            Assert.AreEqual(1000,AIDiagnostics.Percentile(phase,100));
            AIDiagnostics.ResetLifetime();
        }
    }
}
