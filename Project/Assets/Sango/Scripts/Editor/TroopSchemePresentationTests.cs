using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.San11;

namespace Sango.Tests.EditMode
{
    public sealed class TroopSchemePresentationTests
    {
        static int[] Ids(SchemePlan plan, SchemeCue kind) =>
            plan.Events.Where(e => e.Kind == kind).Select(e => e.Id).ToArray();

        [Test]
        public void UsesStrategyTypeAndLeavesAuthoredTimelinesAlone()
        {
            var skill = new Skill { kind = 3, visualType = "Strategy", strategyType = (int)StrategyType.Fire };
            Assert.IsTrue(TroopSchemePresentation.Supports(skill));
            skill.kind = 2;
            Assert.IsFalse(TroopSchemePresentation.Supports(skill));
            skill.kind = 3;
            skill.visualType = "Custom";
            Assert.IsFalse(TroopSchemePresentation.Supports(skill));
            skill.visualType = "DemonSkill";
            Assert.IsFalse(TroopSchemePresentation.Supports(skill));
            skill.strategyType = (int)StrategyType.Yojutsu;
            Assert.IsTrue(TroopSchemePresentation.Supports(skill));
            skill.strategyType = (int)StrategyType.Rakurai;
            skill.visualType = "ThunderboltSkill";
            Assert.IsTrue(TroopSchemePresentation.Supports(skill));
            skill.timelineData = new JObject();
            Assert.IsFalse(TroopSchemePresentation.Supports(skill));
            Assert.IsNull(TroopSchemePresentation.Plan(StrategyType.None, SchemeResult.Success, false, false));
        }

        [TestCase(StrategyType.Fire, 53, 0x1B68, 0x1B8F)]
        [TestCase(StrategyType.Shouka, 54, 0x1B9B, 0x1BAD)]
        [TestCase(StrategyType.Gihou, 50, 0x1BB7, 0x1BC3)]
        [TestCase(StrategyType.Kakuran, 50, 0x1BC4, 0x1BD1)]
        [TestCase(StrategyType.Chinsei, 55, 0x1BD2, 0x1BE3)]
        [TestCase(StrategyType.Fukuhei, 50, 0x1BED, 0x1C03)]
        [TestCase(StrategyType.Doushiuchi, 50, 0x1C0F, 0x1C26)]
        [TestCase(StrategyType.Yojutsu, 56, 0x1C31, 0x1C32)]
        [TestCase(StrategyType.Rakurai, 56, 0x1C3D, 0x1C4C)]
        public void CommonCastAndOutcomeRouting(StrategyType type, int voice, int opening, int failure)
        {
            foreach (SchemeResult outcome in System.Enum.GetValues(typeof(SchemeResult)))
            foreach (var critical in new[] { false, true })
            {
                var plan = TroopSchemePresentation.Plan(type, outcome, critical, true, targetCount: 3);
                var events = plan.Events;
                bool hit = outcome == SchemeResult.Success;
                Assert.AreEqual(opening, Ids(plan, SchemeCue.Opening).Single());
                Assert.AreEqual(voice, Ids(plan, SchemeCue.Voice).First());
                var cast = events.First(e => e.Kind == SchemeCue.Effect);
                Assert.AreEqual(-1, cast.Target);
                Assert.AreEqual(hit && critical ? 79 : 58, cast.Id);
                Assert.AreEqual(hit && critical, Ids(plan, SchemeCue.GlobalSound).Contains(79));
                Assert.AreEqual(!hit || !critical, Ids(plan, SchemeCue.Sound).Contains(57));
                Assert.AreEqual(plan.ImpactMs, events.Single(e => e.Kind == SchemeCue.Settle).Ms);
                Assert.GreaterOrEqual(plan.ImpactMs, cast.Ms + 1000);
                Assert.Greater(plan.DurationMs, events.Last().Ms);
                CollectionAssert.IsOrdered(events.Select(e => e.Ms));
                if (hit) continue;
                Assert.AreEqual(failure, Ids(plan, SchemeCue.Message).Single());
                Assert.IsEmpty(Ids(plan, SchemeCue.Flat));
                Assert.IsEmpty(Ids(plan, SchemeCue.Attack));
                bool detected = outcome == SchemeResult.Detected;
                Assert.AreEqual(detected, Ids(plan, SchemeCue.Effect).Contains(84));
                Assert.AreEqual(detected, Ids(plan, SchemeCue.Sound).Contains(95));
                Assert.AreEqual(detected, Ids(plan, SchemeCue.Voice).Contains(69));
                if (detected) CollectionAssert.DoesNotContain(Ids(plan, SchemeCue.Voice), 70);
            }
        }

        [Test]
        public void CounterTakesPriorityOverCriticalButChainDoesNot()
        {
            var counter = TroopSchemePresentation.Plan(StrategyType.Kakuran, SchemeResult.Success, true, false,
                counter: true, alternate: true, targetPlayer: true);
            var report = counter.Events.First();
            Assert.AreEqual(SchemeCue.Message, report.Kind);
            Assert.AreEqual(0x1D97, report.Id);
            Assert.AreEqual(-1, report.Target);
            Assert.AreEqual(0, report.Ms);
            Assert.AreEqual(1000, counter.Events.Single(e => e.Kind == SchemeCue.Opening).Ms);
            Assert.AreEqual(1000, counter.Events.Single(e => e.Kind == SchemeCue.Effect).Ms);
            Assert.AreEqual(2000, counter.ImpactMs);
            CollectionAssert.AreEqual(new[] { 91 }, Ids(counter, SchemeCue.Sound));
            CollectionAssert.AreEqual(new[] { 77 }, Ids(counter, SchemeCue.Effect));
            CollectionAssert.AreEqual(new[] { 50, 68 }, Ids(counter, SchemeCue.Voice));
            CollectionAssert.AreEqual(new[] { 3 }, Ids(counter, SchemeCue.GlobalSound));
            var chain = TroopSchemePresentation.Plan(StrategyType.Shouka, SchemeResult.Success, true, true,
                chain: true, targetCount: 3);
            CollectionAssert.AreEqual(new[] { 79, 59, 59, 59 }, Ids(chain, SchemeCue.Effect));
            CollectionAssert.IsEmpty(Ids(chain, SchemeCue.Sound)); // PutoutFire owns SE 58.
            var calm = TroopSchemePresentation.Plan(StrategyType.Chinsei, SchemeResult.Success, true, true,
                targetCount: 3, troopTargets: new[] { true, false, true });
            CollectionAssert.AreEqual(new[] { -1, 0, 2 }, calm.Events.Where(e => e.Kind == SchemeCue.Effect).Select(e => e.Target));
        }

        [Test]
        public void OnlyARealChainReportsAfterTheSingleSettlement()
        {
            foreach (var type in new[] { StrategyType.Fire, StrategyType.Shouka, StrategyType.Gihou,
                         StrategyType.Kakuran, StrategyType.Chinsei })
            {
                var spread = TroopSchemePresentation.Plan(type, SchemeResult.Success, false, true,
                    chain: true, targetCount: 3);
                var plan = TroopSchemePresentation.Plan(type, SchemeResult.Success, false, true,
                    chain: true, targetCount: 3, chainReport: true);
                CollectionAssert.DoesNotContain(Ids(spread, SchemeCue.Message), 0x1D96);
                var report = plan.Events.SkipWhile(e => e.Kind != SchemeCue.Settle)
                    .Single(e => e.Kind == SchemeCue.Message && e.Id == 0x1D96);
                Assert.AreEqual(-1, report.Target);
                Assert.AreEqual(spread.ImpactMs, report.Ms);
                Assert.AreEqual(spread.ImpactMs, plan.Events.Single(e => e.Kind == SchemeCue.Settle).Ms);
                Assert.AreEqual(spread.DurationMs + 1000, plan.DurationMs);
                CollectionAssert.AreEqual(Ids(spread, SchemeCue.Effect), Ids(plan, SchemeCue.Effect));
                Assert.AreEqual(1, Ids(plan, SchemeCue.Opening).Length);
            }
            foreach (var plan in new[]
            {
                TroopSchemePresentation.Plan(StrategyType.Fire, SchemeResult.Success, false, true,
                    chain: true, chainReport: true),
                TroopSchemePresentation.Plan(StrategyType.Chinsei, SchemeResult.Success, true, true,
                    targetCount: 2, chainReport: true),
                TroopSchemePresentation.Plan(StrategyType.Gihou, SchemeResult.Failed, false, true,
                    chain: true, targetCount: 2, chainReport: true),
                TroopSchemePresentation.Plan(StrategyType.Kakuran, SchemeResult.Success, false, true,
                    chain: true, targetCount: 2, counter: true, chainReport: true),
                TroopSchemePresentation.Plan(StrategyType.Yojutsu, SchemeResult.Success, true, true,
                    chain: true, targetCount: 2, chainReport: true)
            }) CollectionAssert.DoesNotContain(Ids(plan, SchemeCue.Message), 0x1D96);
        }

        [Test]
        public void StatusSpeechTargetsOnlyAffectedTroopsBeforeSettlement()
        {
            foreach (var type in new[] { StrategyType.Gihou, StrategyType.Kakuran })
            {
                var plan = TroopSchemePresentation.Plan(type, SchemeResult.Success, false, false,
                    chain: true, targetCount: 3, troopTargets: new[] { true, false, true });
                var results = plan.Events.TakeWhile(e => e.Kind != SchemeCue.Settle)
                    .Where(e => e.Kind == SchemeCue.Message && e.Target >= 0).ToArray();
                CollectionAssert.AreEqual(new[] { 0, 2 }, results.Select(e => e.Target));
                Assert.IsTrue(results.All(e => e.Id == (type == StrategyType.Gihou ? 0x16E4 : 0x16D6)));
            }
        }

        [Test]
        public void EmptyGroundAndBuildingsHaveNoOfficerReaction()
        {
            var fire = TroopSchemePresentation.Plan(StrategyType.Fire, SchemeResult.Success, false, true,
                hasTarget: false, alternate: true);
            Assert.AreEqual(0x1B69, Ids(fire, SchemeCue.Opening).Single());
            Assert.AreEqual(0x1B82, Ids(fire, SchemeCue.Message).Single());
            CollectionAssert.AreEqual(new[] { 52 }, Ids(fire, SchemeCue.Voice));
            var building = TroopSchemePresentation.Plan(StrategyType.Fire, SchemeResult.Detected, false, true,
                targetTroop: false);
            CollectionAssert.AreEqual(new[] { 53 }, Ids(building, SchemeCue.Voice));
            CollectionAssert.AreEqual(new[] { 58, 84 }, Ids(building, SchemeCue.Effect));
        }

        [Test]
        public void OnlyThePlayersCriticalAmbushForcesANestedAttackPortrait()
        {
            foreach (StrategyType type in System.Enum.GetValues(typeof(StrategyType)))
            {
                if (type == StrategyType.None) continue;
                foreach (bool player in new[] { false, true })
                foreach (bool critical in new[] { false, true })
                {
                    var plan = TroopSchemePresentation.Plan(type, SchemeResult.Success, critical, player, targetCount: 2);
                    bool expected = player && critical && type == StrategyType.Fukuhei;
                    var portraits = plan.Events.Where(e => e.Kind == SchemeCue.Portrait).ToArray();
                    Assert.AreEqual(expected ? 1 : 0, portraits.Length);
                    if (!expected) continue;
                    Assert.AreEqual(1000, portraits[0].Ms);
                    Assert.AreEqual(-1, portraits[0].Target);
                    Assert.AreEqual(2500, plan.Events.Single(e => e.Kind == SchemeCue.Attack).Ms);
                    Assert.AreEqual(3700, plan.ImpactMs);
                    CollectionAssert.AreEqual(new[] { 79, 75 }, Ids(plan, SchemeCue.Effect));
                }
            }
            var miss = TroopSchemePresentation.Plan(StrategyType.Fukuhei, SchemeResult.Failed, true, true);
            Assert.IsEmpty(Ids(miss, SchemeCue.Portrait));
        }

        [Test]
        public void AttacksUseTheCorrectSourceAndOnlyActualNeighbours()
        {
            var ambush = TroopSchemePresentation.Plan(StrategyType.Fukuhei, SchemeResult.Success, false, true);
            CollectionAssert.AreEqual(new[] { 58, 75 }, Ids(ambush, SchemeCue.Effect));
            CollectionAssert.AreEqual(new[] { 57, 69 }, Ids(ambush, SchemeCue.Sound));
            var strike = ambush.Events.Single(e => e.Kind == SchemeCue.Attack);
            Assert.AreEqual(-1, strike.Id);
            Assert.AreEqual(0, strike.Target);
            Assert.AreEqual(strike.Ms + TroopSchemePresentation.AttackHitMs, ambush.ImpactMs);
            var alone = TroopSchemePresentation.Plan(StrategyType.Doushiuchi, SchemeResult.Success, true, true);
            Assert.IsEmpty(Ids(alone, SchemeCue.Attack));
            foreach (bool critical in new[] { false, true })
            {
                var plan = TroopSchemePresentation.Plan(StrategyType.Doushiuchi, SchemeResult.Success,
                    critical, true, targetCount: 4, troopTargets: new[] { true, false, true, true });
                var strikes = plan.Events.Where(e => e.Kind == SchemeCue.Attack).ToArray();
                CollectionAssert.AreEqual(critical ? new[] { 2, 3 } : new[] { 2 }, strikes.Select(e => e.Target));
                Assert.IsTrue(strikes.All(e => e.Id == 0));
                Assert.AreEqual(strikes.Length, Ids(plan, SchemeCue.Effect).Count(x => x == 62));
                Assert.AreEqual(strikes.Length, Ids(plan, SchemeCue.Sound).Count(x => x == 80));
            }
        }

        [Test]
        public void AmbushAndInfightingVoiceTheRightOfficerAtEachAttackAndHit()
        {
            var ambush = TroopSchemePresentation.Plan(StrategyType.Fukuhei, SchemeResult.Success,
                true, true, visualSeed: 4357u);
            CollectionAssert.AreEqual(new[] { 50, 67 }, Ids(ambush, SchemeCue.Voice));
            var defender = ambush.Events.Last(e => e.Kind == SchemeCue.Voice);
            Assert.AreEqual(0, defender.Target);
            Assert.AreEqual(ambush.ImpactMs, defender.Ms);
            var fight = TroopSchemePresentation.Plan(StrategyType.Doushiuchi, SchemeResult.Success,
                true, false, targetCount: 4, troopTargets: new[] { true, true, false, true }, visualSeed: 4357u);
            var voices = fight.Events.Where(e => e.Kind == SchemeCue.Voice).ToArray();
            CollectionAssert.AreEqual(new[] { 50, 28, 66, 28, 67 }, voices.Select(e => e.Id));
            CollectionAssert.AreEqual(new[] { -1, 0, 1, 0, 3 }, voices.Select(e => e.Target));
            CollectionAssert.AreEqual(new[] { 0, 1000, 2200, 3500, 4700 }, voices.Select(e => e.Ms));
            Assert.AreEqual(2200, fight.Events.Single(e => e.Kind == SchemeCue.Settle).Ms);
            var alternate = TroopSchemePresentation.Plan(StrategyType.Doushiuchi, SchemeResult.Success,
                false, true, targetCount: 2);
            CollectionAssert.AreEqual(new[] { 50, 29, 66 }, Ids(alternate, SchemeCue.Voice));
        }

        [Test]
        public void YojutsuWaitsForThePrimaryEffectThenEachAffectedTroop()
        {
            var plan = TroopSchemePresentation.Plan(StrategyType.Yojutsu, SchemeResult.Success, true, true,
                targetCount: 3, troopTargets: new[] { true, false, true });
            CollectionAssert.AreEqual(new[] { 120, 79 }, Ids(plan, SchemeCue.GlobalSound));
            CollectionAssert.AreEqual(new[] { 126 }, Ids(plan, SchemeCue.Flat));
            CollectionAssert.AreEqual(new[] { 81, 84, 84 }, Ids(plan, SchemeCue.Sound));
            CollectionAssert.AreEqual(new[] { 79, 63, 68, 68 }, Ids(plan, SchemeCue.Effect));
            var effects = plan.Events.Where(e => e.Kind == SchemeCue.Effect).ToArray();
            CollectionAssert.AreEqual(new[] { -1, 0, 0, 2 }, effects.Select(e => e.Target));
            CollectionAssert.AreEqual(new[] { 1000, 2000, 4000, 4500 }, effects.Select(e => e.Ms));
            Assert.AreEqual(5000, plan.ImpactMs);
        }

        [Test]
        public void YojutsuDefersItsOnlyResponseUntilTheStatusRollsAreSettled()
        {
            var plan = TroopSchemePresentation.Plan(StrategyType.Yojutsu, SchemeResult.Success,
                false, false, targetCount: 3, hasTarget: false,
                troopTargets: new[] { false, true, true }, visualSeed: 4357u);
            CollectionAssert.AreEqual(new[] { 56, 68 }, Ids(plan, SchemeCue.Voice));
            var response = plan.Events.SkipWhile(e => e.Kind != SchemeCue.Settle)
                .Single(e => e.Kind == SchemeCue.Voice);
            Assert.AreEqual(0, response.Target);
            Assert.AreEqual(plan.ImpactMs, response.Ms);
            Assert.AreEqual(2000, response.Ms);
            var empty = TroopSchemePresentation.Plan(StrategyType.Yojutsu, SchemeResult.Success,
                false, false, targetCount: 2, hasTarget: false, troopTargets: new[] { false, false });
            Assert.AreEqual(56, Ids(empty, SchemeCue.Voice).Single());
        }

        [Test]
        public void LightningWaitsOnlyOnTroopsAndAiHasNoCutIn()
        {
            foreach (bool player in new[] { false, true })
            {
                var plan = TroopSchemePresentation.Plan(StrategyType.Rakurai, SchemeResult.Success, false, player,
                    targetCount: 3, hasTarget: false, lightningJitter: 25, troopTargets: new[] { false, true, false });
                Assert.AreEqual(player, Ids(plan, SchemeCue.Flat).Contains(127));
                Assert.AreEqual(player, Ids(plan, SchemeCue.GlobalSound).Contains(121));
                var strikes = plan.Events.Where(e => e.Kind == SchemeCue.Effect && e.Id == 64);
                int start = player ? 2000 : 1000;
                CollectionAssert.AreEqual(new[] { start, start + 125, start + 1250 }, strikes.Select(e => e.Ms));
                CollectionAssert.AreEqual(new[] { 0, 1, 2 }, strikes.Select(e => e.Target));
                var reaction = plan.Events.Single(e => e.Kind == SchemeCue.Reaction);
                Assert.AreEqual(29, reaction.Id);
                Assert.AreEqual(1, reaction.Target);
                Assert.AreEqual(start + 250, reaction.Ms);
                CollectionAssert.AreEqual(new[] { 64, 64, 36, 64 },
                    plan.Events.Where(e => e.Ms >= start && e.Kind == SchemeCue.Effect).Select(e => e.Id));
                var hit = plan.Events.Where(e => e.Ms == reaction.Ms);
                CollectionAssert.AreEqual(new[] { 29, 36, 60, 66 }, hit.Select(e => e.Id));
                Assert.IsTrue(hit.All(e => e.Target == 1));
                Assert.AreEqual(start + 1375, plan.ImpactMs);
            }
        }

        [Test]
        public void LightningSamplesEachStrikeAndOnlyTroopsConsumeAHitVoice()
        {
            // 444150 with seed 4357 yields 2867219139, 1585203162, 3113124129,
            // 2953900839, 2463794868. The middle strike lands on a building.
            var plan = TroopSchemePresentation.Plan(StrategyType.Rakurai, SchemeResult.Success, true, false,
                targetCount: 3, troopTargets: new[] { true, false, true }, visualSeed: 4357u);
            var hit = plan.Events.Where(e => e.Kind == SchemeCue.Effect && e.Id == 36);
            CollectionAssert.AreEqual(new[] { 1139, 2407 }, hit.Select(e => e.Ms));
            CollectionAssert.AreEqual(new[] { 0, 2 }, hit.Select(e => e.Target));
            CollectionAssert.AreEqual(new[] { 56, 66, 66 }, Ids(plan, SchemeCue.Voice));
            CollectionAssert.AreEqual(new[] { 85, 60, 85, 85, 60 }, Ids(plan, SchemeCue.Sound));
            CollectionAssert.DoesNotContain(Ids(plan, SchemeCue.Effect), 44);
            Assert.AreEqual(3407, plan.ImpactMs);
        }
    }
}
