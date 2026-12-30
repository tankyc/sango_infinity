using NUnit.Framework;
using Sango.Core;
using Sango.Core.San11;
using Sango.Render;
using UnityEngine;

namespace Sango.Tests.EditMode
{
    public sealed class FireTrapTests
    {
        sealed class Probe : Building
        {
            internal System.Action<int, SangoObject> callback;
            public override bool ChangeDurability(int num, SangoObject atk, bool showDamage = true)
            {
                callback(num, atk);
                return false;
            }
        }

        [TestCase(StrategyType.Fire)]
        [TestCase(StrategyType.Rakurai)]
        public void IgnitingOfficerIsScopedToOneHitAndNeverReplacesTheFire(StrategyType type)
        {
            var caster = new Troop();
            var skill = new SkillInstance
            {
                master = caster,
                skill = new Skill { kind = 3, visualType = "Strategy", strategyType = (int)type }
            };
            var target = new Probe();
            var other = new Probe();
            var fire = new Fire();
            var damage = new FireDamageEvent();
            damage.Init(fire, 27, null, target, ignition: skill);
            target.callback = (amount, source) =>
            {
                Assert.AreEqual(-27, amount);
                Assert.AreSame(fire, source);
                Assert.AreSame(caster, FireDamageEvent.IgnitionPresenter(source, target));
                Assert.IsNull(FireDamageEvent.IgnitionPresenter(source, other));
                Assert.IsNull(FireDamageEvent.IgnitionPresenter(new Fire(), target));
                var nested = new FireDamageEvent();
                nested.Init(fire, 8, null, other);
                other.callback = (_, hit) => Assert.IsNull(FireDamageEvent.IgnitionPresenter(hit, other));
                nested.Enter(null);
                Assert.AreSame(caster, FireDamageEvent.IgnitionPresenter(source, target));
                throw new System.OperationCanceledException();
            };
            Assert.Throws<System.OperationCanceledException>(() => damage.Enter(null));
            Assert.IsNull(FireDamageEvent.IgnitionPresenter(fire, target));
            damage.Init(fire, 4, null, target);
            target.callback = (_, hit) => Assert.IsNull(FireDamageEvent.IgnitionPresenter(hit, target));
            damage.Enter(null);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void QueuedFireKeepsItsOwnTrapDirection(bool known)
        {
            var origin = known ? new Cell(1, 2) : null;
            var next = new Cell(3, 2);
            var trap = new Probe { CenterCell = new Cell(2, 2) };
            var fire = new Fire { srcCell = origin };
            var hit = new FireDamageEvent();
            hit.Init(fire, 1, null, trap);
            fire.srcCell = next;
            trap.callback = (_, source) =>
            {
                Assert.AreSame(fire, source);
                Assert.AreSame(origin, BuildingTrapEffect.ResolveSourceCell(source, trap.CenterCell));
                Assert.AreSame(next, BuildingTrapEffect.ResolveSourceCell(source, new Cell(4, 2)));
            };
            hit.Enter(null);
            Assert.AreSame(next, BuildingTrapEffect.ResolveSourceCell(fire, trap.CenterCell));
            hit.Init(fire, 1, null, trap);
            trap.callback = (_, source) => Assert.AreSame(next,
                BuildingTrapEffect.ResolveSourceCell(source, trap.CenterCell));
            hit.Enter(null);
        }

        sealed class Garrison : City
        {
            public override bool ChangeDurability(int num, SangoObject atk, bool showDamage = true) => false;
        }

        [Test]
        public void LargeFireCannotSpareGarrisonThroughOverflow()
        {
            var city = new Garrison { troops = 5000, BelongCorps = new Corps { BelongForce = new Force() } };
            var hit = new FireDamageEvent();
            hit.Init(new Fire { damage = int.MaxValue, intelligence = 50 }, 1, null, city);
            hit.Enter(null);
            Assert.Zero(city.troops);
        }

        [Test]
        public void NegativeQueuedFireCannotRepairAFacility()
        {
            int delta = 0;
            var building = new Probe { callback = (amount, source) => delta = amount };
            var hit = new FireDamageEvent();
            hit.Init(new Fire(), -100, null, building);
            hit.Enter(null);
            Assert.Zero(delta);
        }

        [Test]
        public void QueuedGarrisonDamageUsesTheFireAtIgnition()
        {
            var city = new Garrison { troops = 5000, BelongCorps = new Corps { BelongForce = new Force() } };
            var fire = new Fire { damage = 300, intelligence = 50 };
            var hit = new FireDamageEvent();
            hit.Init(fire, 1, null, city);
            fire.damage = 1000;
            fire.intelligence = 100;
            hit.Enter(null);
            Assert.That(5000 - city.troops, Is.InRange(320, 479));
            int left = city.troops;
            hit.Init(fire, 1, null, city);
            hit.Enter(null);
            Assert.That(left - city.troops, Is.InRange(960, 1439));
        }

        [Test]
        public void EarlierExplosionInvalidatesTheQueuedBuildingHit()
        {
            var target = new Probe { IsAlive = true };
            target.callback = (_, _) => Assert.Fail("Already removed by a chain");
            var hit = new FireDamageEvent();
            hit.Init(new Fire(), 30, null, target);
            target.IsAlive = false;
            hit.Enter(null);
            Assert.True(hit.IsDone);
        }

        [Test]
        public void ImmunityAndFacilityHitsFollowTheExplosionWithoutAddingWaits()
        {
            var show = new FireTrapEvent(BuildingKindType.HellFire, Vector3.zero, new Person(), 4357);
            show.Explosion(BuildingKindType.HellFire, Vector3.zero);
            float wait = show.WaitSeconds;
            Assert.That(wait, Is.InRange(1.6f, 1.6991f));
            show.Immunity(Vector3.right, true);
            show.Immunity(Vector3.left, false);
            show.Destruction(Vector3.forward);
            Assert.AreEqual(wait, show.WaitSeconds);
            Assert.AreEqual(4, show.Bursts.Count);
            Assert.AreEqual(86, show.Bursts[1].Effect);
            Assert.AreEqual(97, show.Bursts[1].LaunchSound);
            Assert.AreEqual(-1, show.Bursts[2].Effect, "Generic immunity has no deity portrait");
            Assert.AreEqual(92, show.Bursts[3].Effect);
            Assert.AreEqual(59, show.Bursts[3].LaunchSound);
            for (int i = 1; i < show.Bursts.Count; ++i) Assert.AreEqual(wait, show.Bursts[i].Start);
        }

        [Test]
        public void IncomingProjectileCanBeSeenWithoutTheLauncher()
        {
            var camera = new GameObject("Trap view", typeof(Camera)).GetComponent<Camera>();
            try
            {
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = 10;
                camera.aspect = 1;
                Assert.False(FireTrapEvent.InView(new Vector3(-20, 0, 10), camera));
                Assert.True(FireTrapEvent.InView(new Vector3(0, 0, 10), camera));
                Assert.False(FireTrapEvent.InView(new Vector3(0, 0, -10), camera));
            }
            finally { UnityEngine.Object.DestroyImmediate(camera.gameObject); }
        }

        [TestCase(BuildingKindType.Fire, 121, 101, 61)]
        [TestCase(BuildingKindType.HellFire, 122, 116, 62)]
        [TestCase(BuildingKindType.Inferno, 123, 117, 62)]
        [TestCase(BuildingKindType.FireShip, -1, -1, 61)]
        public void ExplosionUsesOneStationaryBurstAtTheDetonatingTrap(BuildingKindType kind,
            int flat, int fanfare, int sound)
        {
            Vector3 point = new Vector3(20, 3, 40);
            var show = new FireTrapEvent(kind, point, new Person(), 4357);
            show.Explosion(kind, point);
            Assert.AreEqual(flat, FireTrapEvent.Opening(kind));
            Assert.AreEqual(fanfare, San11Sound.TrapCutIn(kind));
            Assert.AreEqual(1, show.Bursts.Count);
            var burst = show.Bursts[0];
            Assert.AreEqual(flat < 0 ? 0f : 1.5f, burst.Start);
            Assert.AreEqual(15, burst.Effect);
            Assert.AreEqual(sound, burst.LaunchSound);
            Assert.AreEqual(-1, burst.ImpactSound);
            Assert.AreEqual(point, burst.Origin);
            Assert.AreEqual(0, burst.Travel);
        }

        [TestCase(BuildingKindType.FireBall, 121, 3, 105, 107)]
        [TestCase(BuildingKindType.HellFireBall, 122, 5, 106, 108)]
        [TestCase(BuildingKindType.InfernoBall, 123, 4, 107, 109)]
        public void FireballUsesOnlyTheEnqueuedCellsIncludingTheBlocker(BuildingKindType kind,
            int flat, int max, int flight, int launch)
        {
            Assert.AreEqual(flat, FireTrapEvent.Opening(kind));
            for (int count = 0; count <= max; ++count)
            {
                var show = new FireTrapEvent(kind, Vector3.zero, null, 4357);
                Vector3 step = new Vector3(20, 0, 0);
                show.Explosion(kind, Vector3.zero);
                show.Flight(kind, count, Vector3.zero, step, step * (count - 1), step * count);
                Assert.AreEqual(count > 1, show.HasWork);
                if (count <= 1) continue;
                Assert.AreEqual(1, show.Bursts.Count);
                var burst = show.Bursts[0];
                Assert.AreEqual(flight, burst.Effect);
                Assert.AreEqual(launch, burst.LaunchSound);
                Assert.AreEqual(108, FireTrapEvent.Impact);
                Assert.AreEqual(106, burst.ImpactSound);
                Assert.AreEqual(0, burst.Start);
                Assert.AreEqual(count, burst.Cells);
                Assert.AreEqual((count - 1) * .25f, burst.Travel);
                Assert.AreEqual(step, burst.Position(0));
                Assert.AreEqual(step * count, burst.Position(1));
                Assert.AreEqual(burst.To, burst.Position(2));
            }
        }

        [Test]
        public void FlightUsesIndependentTerrainSlopesAtBothEnds()
        {
            var show = new FireTrapEvent(BuildingKindType.InfernoBall, Vector3.zero, null, 1);
            show.Flight(BuildingKindType.InfernoBall, 4, Vector3.zero,
                new Vector3(20, 2, 0), new Vector3(60, 5, 0), new Vector3(80, 1, 0));
            var shot = show.Bursts[0];
            Assert.AreEqual(new Vector3(20, 2, 0), shot.Launch);
            Assert.AreEqual(new Vector3(20, -4, 0), shot.Landing);
            Assert.AreEqual(new Vector3(50, 2.25f, 0), shot.Position(.5f));
            Assert.AreEqual(31.25f, shot.Position(.25f).x);
        }

        [Test]
        public void ChainStartsOneCutInAndOnlyRadialExplosionsDelayLaterBursts()
        {
            var show = new FireTrapEvent(BuildingKindType.Fire, Vector3.zero, new Person(), 4357);
            show.Explosion(BuildingKindType.Fire, Vector3.zero);
            show.Flight(BuildingKindType.FireBall, 2, Vector3.zero, Vector3.forward, Vector3.forward,
                2 * Vector3.forward);
            show.Explosion(BuildingKindType.HellFire, Vector3.right);
            show.Explosion(BuildingKindType.FireShip, Vector3.left);
            Assert.AreEqual(4, show.Bursts.Count);
            Assert.AreEqual(1.5f, show.Bursts[0].Start);
            Assert.AreEqual(1.639f, show.Bursts[1].Start, .00001f);
            Assert.AreEqual(show.Bursts[1].Start, show.Bursts[2].Start);
            Assert.AreEqual(1.801f, show.Bursts[3].Start, .00001f);
        }
    }
}
