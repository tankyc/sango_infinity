using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.San11;
using Sango.Render;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using IO = System.IO;

namespace Sango.Tests.EditMode
{
    public sealed class SchemePlaybackTests
    {
        [OneTimeSetUp]
        public void Setup()
        {
            if (string.IsNullOrEmpty(Path.ContentRootPath)) Path.Init();
        }

        [TearDown]
        public void Clear() => SchemePlayback.CancelAll();

        [Test]
        public void StockSkillsUseTheMatchingPresentationAndVoice()
        {
            var path = IO.Path.Combine(Application.dataPath, "../../Build/Content/Data/Common/Skills.json");
            var skills = JObject.Parse(IO.File.ReadAllText(path))["Skills"];
            var bank = AssetDatabase.LoadAssetAtPath<San11TroopLibrary>("Assets/Mods/Content/Assets/Troops/Catalog.asset");
            for (int id = 3; id <= 21; ++id)
            {
                int action = TroopSpellSkillEvent.TacticAction(id);
                Assert.AreEqual(bank.Resolve(id, id >= 19, id == 16).action, action);
                Assert.GreaterOrEqual(San11Sound.TacticLine(action, false), 0);
                Assert.GreaterOrEqual(San11Sound.TacticLine(action, true), 0);
            }
            var types = new HashSet<StrategyType>();
            for (int id = 22; id <= 30; ++id)
            {
                var data = skills[id.ToString()].ToObject<Skill>();
                Assert.True(TroopSchemePresentation.Supports(data), data.Name);
                Assert.True(types.Add((StrategyType)data.strategyType));
                var cast = new SkillInstance { skill = data, master = new Troop { cell = new Cell() } };
                var evt = new TroopSpellSkillCriticalEvent();
                evt.Init(cast, new Cell(), 120);
                Assert.True(evt.Critical);
                Assert.False(evt.HasCutIn, data.Name);
            }
            Assert.AreEqual(9, types.Count);
        }

        sealed class CountDuelRolls : System.Random
        {
            public int Calls;
            public override int Next(int maxValue)
            {
                Calls++;
                return maxValue - 1;
            }
        }

        [Test]
        public void ReusingATacticRollsOnceForEachSeparateCast()
        {
            const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.NonPublic;
            var random = typeof(Sango.Core.Duel.DuelRandom).GetField("s_random", hidden | System.Reflection.BindingFlags.Static);
            var oldRandom = random.GetValue(null);
            var oldEnd = GameEvent.OnSkillActionEnd;
            var rolls = new CountDuelRolls();
            var caster = new Troop { IsAlive = true, duelChance = 1 };
            var skill = new SkillInstance
            {
                skill = new Skill { kind = 2 }, master = caster,
                canTriggerDuel = true, tempSuccessFactor = 100
            };
            var cell = new Cell { troop = new Troop { IsAlive = true } };
            var cast = new TroopSpellSkillEvent();
            var acted = typeof(TroopSpellSkillEvent).GetField("isAction", hidden | System.Reflection.BindingFlags.Instance);
            var trigger = typeof(Sango.Core.Duel.DuelSkillTrigger).GetMethod("OnSkillActionEnd",
                hidden | System.Reflection.BindingFlags.Static);
            int completions = 0;
            try
            {
                random.SetValue(null, rolls);
                GameEvent.OnSkillActionEnd = (a, b, c, d) =>
                {
                    completions++;
                    trigger.Invoke(null, new object[] { a, b, c, d });
                };
                cast.Init(skill, cell, 100);
                cast.Exit(null);
                Assert.Zero(completions, "未命中的取消施法不结算");
                for (int i = 1; i <= 2; i++)
                {
                    cast.Init(skill, cell, 100);
                    acted.SetValue(cast, true);
                    cast.Exit(null);
                    Assert.AreEqual(i, rolls.Calls);
                }
                cast.Exit(null);
                Assert.AreEqual(2, completions);
                Assert.AreEqual(2, rolls.Calls);
            }
            finally
            {
                GameEvent.OnSkillActionEnd = oldEnd;
                random.SetValue(null, oldRandom);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReentrantSkillExitCannotSendCompletionTwice(bool failed)
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic;
            var skill = new SkillInstance { master = new Troop { IsAlive = true }, skill = new Skill { kind = 3 } };
            var cell = new Cell { troop = new Troop { IsAlive = true } };
            RenderEventBase cast;
            if (failed)
            {
                var miss = new TroopSpellSkillFailEvent();
                miss.Init(skill.master, skill, cell);
                cast = miss;
            }
            else
            {
                var hit = new TroopSpellSkillEvent();
                hit.Init(skill, cell, 100);
                cast = hit;
            }
            cast.GetType().GetField("isAction", flags).SetValue(cast, true);
            var oldEnd = GameEvent.OnSkillActionEnd;
            var oldMiss = GameEvent.OnTroopSkillFailed;
            int completed = 0, missed = 0;
            try
            {
                GameEvent.OnSkillActionEnd = (a, b, c, d) => { if (++completed == 1) cast.Exit(null); };
                GameEvent.OnTroopSkillFailed = (a, b, c) => missed++;
                cast.Exit(null);
                cast.Exit(null);
                Assert.AreEqual(1, completed);
                Assert.AreEqual(failed ? 1 : 0, missed);
            }
            finally
            {
                GameEvent.OnSkillActionEnd = oldEnd;
                GameEvent.OnTroopSkillFailed = oldMiss;
            }
        }

        [Test]
        public void CriticalComboUsesItsQueuedResultEvenWhenTheSharedSkillChanges()
        {
            var skill = new SkillInstance { skill = new Skill { kind = 2 }, master = new Troop() };
            var evt = new TroopSpellSkillEvent();
            evt.Init(skill, new Cell(), 120);
            skill.tempCriticalFactor = 100;
            Assert.True(evt.Critical);
            evt.Init(skill, new Cell(), 100);
            skill.tempCriticalFactor = 120;
            Assert.False(evt.Critical);
            skill.skill.kind = 1;
            evt.Init(skill, new Cell(), 120);
            Assert.False(evt.Critical);
            Assert.AreEqual(1500, TroopSkillCutIn.TacticSeconds * 1000);
        }

        static SchemePlayback Start(SchemeResult result)
        {
            var cast = new SkillInstance
            {
                skill = new Skill { kind = 3, visualType = "Strategy", strategyType = (int)StrategyType.Gihou },
                master = new Troop { cell = new Cell() }, atkOffsetPoint = System.Array.Empty<int>()
            };
            return SchemePlayback.Begin(cast, new Cell { troop = new Troop() }, result, true);
        }

        [Test]
        public void PauseCatchUpAndSynchronousResetCannotRepeatSettlement()
        {
            foreach (SchemeResult result in System.Enum.GetValues(typeof(SchemeResult)))
            {
                int calls = 0;
                using var show = Start(result);
                Assert.NotNull(show);
                Assert.False(show.Play(0f, () => calls++));
                Assert.False(show.Play(.99f, () => calls++));
                Assert.False(show.Play(.99f, () => calls++));
                Assert.Zero(calls);
                Assert.False(show.Play(1f, () => calls++));
                Assert.True(show.Play(99f, () => calls++));
                Assert.AreEqual(1, calls);
                using var reset = Start(result);
                Assert.True(reset.Play(99f, () => { calls++; SchemePlayback.CancelAll(); }));
                Assert.True(reset.Play(100f, () => calls++));
                Assert.AreEqual(2, calls);
                using var cancelled = Start(result);
                SchemePlayback.CancelAll();
                Assert.True(cancelled.Play(100f, () => calls++));
                Assert.AreEqual(2, calls);
            }
        }

        [Test]
        public void OnlyCuredTroopsReceiveTheCalmFlash()
        {
            int chaos = (int)TroopStateFlag.Chaos, flee = (int)TroopStateFlag.Escape;
            int poison = (int)TroopStateFlag.Poison;
            Assert.False(SchemePlayback.Recovered(0, 0));
            Assert.False(SchemePlayback.Recovered(poison, 0));
            Assert.False(SchemePlayback.Recovered(flee, flee));
            Assert.True(SchemePlayback.Recovered(chaos | flee, 0));
            Assert.True(SchemePlayback.Recovered(chaos | poison, poison));
            Assert.True(SchemePlayback.Recovered(flee, 0));
            var plan = TroopSchemePresentation.Plan(StrategyType.Chinsei, SchemeResult.Success,
                true, true, targetCount: 3);
            Assert.AreEqual(3, plan.Events.SkipWhile(e => e.Kind != SchemeCue.Settle)
                .Count(e => e.Kind == SchemeCue.Effect && e.Id == 60));
        }

        sealed class VisibleFacility : ObjectRender
        {
            public override bool IsEffectVisible() => true;
        }

        // Model the facility's removal without placing it in a live scenario.
        sealed class BurnTarget : Building
        {
            public int Hits;
            public override bool ChangeDurability(int num, SangoObject source, bool showDamage = true)
            {
                ++Hits;
                IsAlive = false;
                CenterCell = null;
                Render = null;
                return true;
            }
        }

        [Test]
        public void DelayedIgnitionRetainsItsPointButDoesNotLeakIntoNextBurn()
        {
            var target = new BurnTarget { CenterCell = new Cell(), Render = new VisibleFacility(), IsAlive = true };
            var cast = new SkillInstance { skill = new Skill { kind = 3, visualType = "Strategy",
                strategyType = (int)StrategyType.Fire } };
            var damage = new FireDamageEvent();
            damage.Init(new Fire(), 1, null, target, ignition: cast);
            damage.Enter(null);
            Assert.AreEqual(1, target.Hits);
            Assert.IsNull(target.CenterCell);
            Assert.True(damage.IsVisible());
            damage.Init(new Fire(), 1, null, null);
            Assert.False(damage.IsVisible());
        }

        [Test]
        public void PartiallyPreparedEffectsFinishOnDemandWithoutLoadingClipsTwice()
        {
            using var effects = new SchemeEffects();
            Assert.IsTrue(effects.PrepareStep()); // 部队目录
            Assert.IsTrue(effects.PrepareStep()); // 普通材质
            Assert.IsTrue(effects.PrepareStep()); // 叠加材质
            Assert.AreEqual(0, effects.SampledCount);
            Assert.IsTrue(effects.PrepareStep());
            Assert.That(effects.SampledCount, Is.GreaterThan(0).And.LessThan(SchemeEffects.Ids.Length));
            Assert.AreEqual(6f, effects.Duration(13));
            Assert.AreEqual(SchemeEffects.Ids.Length, effects.SampledCount);
            Assert.IsFalse(effects.PrepareStep());
            Assert.IsTrue(effects.CanDrawFire());
        }

        [Test]
        public void ReleasingMapCancelsUnfinishedEffectAtlas()
        {
            SchemeEffects.ReleaseMap();
            var pending = SchemeEffects.Shared;
            for (int i = 0; i < SchemeEffects.Ids.Length + 5; ++i)
                Assert.IsTrue(pending.PrepareStep());
            Assert.IsNotNull(pending.FireParticles);
            SchemeEffects.ReleaseMap();
            Assert.IsNull(SchemeEffects.Current);
            Assert.AreEqual(0, pending.SampledCount);
            Assert.IsNull(pending.FireParticles);
            Assert.IsFalse(pending.PrepareStep());
        }

        [Test]
        public void InvalidClipCannotContributePagesToTheSharedAtlas()
        {
            using var data = new Unity.Collections.NativeArray<San11TroopEffect.Sample>(new[]
            {
                default(San11TroopEffect.Sample), // header
                new San11TroopEffect.Sample { tick = 0, image = 31 },
                new San11TroopEffect.Sample { tick = 0, image = 31 },
                new San11TroopEffect.Sample { tick = 2, image = 0 }
            }, Unity.Collections.Allocator.Temp);
            var pages = new SortedSet<int> { 13 };

            Assert.Throws<IO.InvalidDataException>(() => SchemeEffects.Clip.IndexFrames(data, 1, pages));
            CollectionAssert.AreEqual(new[] { 13 }, pages);
            CollectionAssert.AreEqual(new[] { 1, 3, 3, 4 }, SchemeEffects.Clip.IndexFrames(data, 2, pages));
            CollectionAssert.AreEqual(new[] { 0, 13, 31 }, pages);
        }

        [Test]
        public void AllSchemeClipsMatchTheInstalledDefinitions()
        {
            var bank = new EffectLibrary();
            var pages = new SortedSet<int>();
            using var fx = new SchemeEffects();
            foreach (int id in SchemeEffects.Ids)
            {
                var clip = new SchemeEffects.Clip(bank, id, pages);
                Assert.AreEqual(clip.Duration, fx.Duration(id), $"FX {id}");
                Assert.AreEqual(clip.frames.GetData<San11TroopEffect.Sample>().Length, clip.starts.Last());
                Assert.Greater(clip.Duration, 0);
            }
            Assert.AreEqual(SchemeEffects.Ids.Length, fx.SampledCount); // 79 uses camera node 1
            Assert.AreEqual(6f, fx.Duration(TroopMarchEffects.Effect));
            CollectionAssert.IsSubsetOf(new[] { 10, 13, 15, 20 }, pages);
            Assert.True(fx.CanDrawFire());
            Assert.AreEqual(6f,fx.Duration(13));
            Assert.AreEqual(72/60f,fx.Duration(36), "shared troop impact");
            for (int id=105; id<=107; ++id)
                for (int n=2; n<=SchemeEffects.Range(id); ++n)
                    Assert.AreEqual((15*(n-1)+29)/60f,fx.Duration(id,n),$"Fireball {id}, {n} cells");
        }

        [Test]
        public void FireReplaysIndependentTrajectoriesAndStopsOnlyAttachedFlames()
        {
            using var fx = new SchemeEffects();
            Assert.True(fx.CanDrawFire());
            var particles = fx.FireParticles;
            Assert.AreEqual(106, particles.TrackCount);
            var clip = new SchemeEffects.Clip(new EffectLibrary(),13,new SortedSet<int>());
            var buffer = new MapFireParticles.Particle[48];
            int tail = 0;
            for (int tick=0; tick<360; ++tick)
            {
                // Compare every submitted quad, including the original order.
                if (tick < 259)
                {
                    int count = particles.SampleFrame(tick,0,int.MaxValue,buffer);
                    Assert.AreEqual(clip.starts[tick+1]-clip.starts[tick],count,$"Tick {tick}");
                    for (int i=0; i<count; i++)
                        Assert.AreEqual(clip.starts[tick]+i,buffer[i].Index,$"Tick {tick} slot {i}");
                }
                // Reference capture: release the handle at tick 240 using 413470.
                int remaining = particles.SampleFrame(tick,0,240,buffer);
                tail += remaining;
                if (tick < 240) continue;
                if (tick == 334) Assert.AreEqual(1,remaining);
                if (tick >= 335) Assert.Zero(remaining);
                for (int i=0; i<remaining; ++i)
                    Assert.False(buffer[i].Group is 0 or 6);
            }
            Assert.AreEqual(5274,tail);
        }

        [Test]
        public void MapFireDoesNotReplayIgnitionOrSynchronizeAdjacentCells()
        {
            using var fx = new SchemeEffects();
            Assert.True(fx.CanDrawFire());
            var first = new MapFireParticles.Particle[48];
            var second = new MapFireParticles.Particle[48];
            int different = 0;
            for (int tick=180; tick<180+4560; ++tick)
            {
                int count = fx.FireParticles.SampleFrame(tick,0,int.MaxValue,first);
                int other = fx.FireParticles.SampleFrame(tick,0xa6581f58,int.MaxValue,second);
                if (count != other || first[0].Index != second[0].Index) ++different;
                if (count < 17 || count > 27 || other < 13 || other > 32)
                    Assert.Fail($"Particle count {count}/{other} at tick {tick}");
                for (int i=0; i<count; i++)
                    if (first[i].Group is 4 or 5 or 7) Assert.Fail($"Re-ignited at tick {tick}");
            }
            Assert.Greater(different,4500);
        }

        [Test]
        public void NormalCastRetainsBothCirclingEmitters()
        {
            var clip = new SchemeEffects.Clip(new EffectLibrary(), 58, new SortedSet<int>());
            var frames = clip.frames.GetData<San11TroopEffect.Sample>();
            int sparks = 0;
            for (int i = 1; i < frames.Length; ++i)
            {
                var p = frames[i];
                // Unresolved 458F90 / 459220 used to send both trails to 1e33
                // one tick after they were emitted, outside the camera frustum.
                if (!(p.position.sqrMagnitude < 100 * 100)) Assert.Fail($"Invalid position at {p.tick}");
                if (p.image == 31) ++sparks;
            }
            Assert.AreEqual(720, sparks);
        }

        // Batch mode can advance several EditMode test steps in one player frame.
        // Cross a complete player update, including deferred Destroy, before checking the scene.
        static System.Collections.IEnumerator AdvancePlayerFrames()
        {
            int start = Time.frameCount;
            float deadline = Time.realtimeSinceStartup + 5f;
            while (Time.frameCount - start < 2 && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.GreaterOrEqual(Time.frameCount - start, 2, "Player loop did not advance");
        }

        [UnityTest]
        public System.Collections.IEnumerator CriticalsUseTheGameWindowAndMapCanvas()
        {
            yield return new EnterPlayMode();
            if (!UnityEngine.Object.FindObjectOfType<GameStart>())
                yield return UnityEngine.SceneManagement.SceneManager.LoadSceneAsync("Game");
            for (int i=0; i<180 && Window.Instance.GetWindow("window_start")?.ugui_instance==null; ++i)
                yield return null;
            // Don't capture locals across EnterPlayMode's assembly reload.
            var game = Game.Instance;
            var scenario = new Scenario(Sango.Path.FindFile("Scenario/Scenario.json"));
            static void Pause(Scenario s) => s.PauseTrunCount = s.Info.turnCount;
            GameEvent.OnWorldLoadStart += Pause;
            try { Scenario.StartScenario(scenario); }
            finally { GameEvent.OnWorldLoadStart -= Pause; }
            float deadline = Time.realtimeSinceStartup+15;
            while (SeasonTransition.Blocking && Time.realtimeSinceStartup<deadline) yield return null;
            Assert.False(SeasonTransition.Blocking);
            yield return new WaitForSecondsRealtime(1);
            Cell cell = null;
            for (int i=1; i<=42; ++i)
            {
                var center = scenario.citySet.Get(i)?.CenterCell;
                if (center == null || !FogIntel.IsWorldPosVisible(center.Position)) continue;
                cell = center;
                break;
            }
            Assert.NotNull(cell);
            var caster = new Troop { Leader = new Person { headIconID=17 }, cell = cell };
            TroopSkillCutIn.Show(caster,0,TroopSkillCutIn.TacticSeconds);
            yield return null;
            Assert.True(TroopSkillCutIn.Sample(49/60f));
            Assert.True(Window.Instance.GetWindow("window_skill_crit").ugui_instance.IsOpen);
            ScreenCapture.CaptureScreenshot("Temp/Skill-Map-Tactic.png");
            yield return null;
            Assert.False(TroopSkillCutIn.Sample(1.5f));
            Assert.True(TroopSkillCutIn.IsOpen, "Tactic must keep its six fade frames");
            Assert.False(TroopSkillCutIn.Sample(1.6f));
            Assert.False(TroopSkillCutIn.IsOpen);
            TroopSkillCutIn.Show(127,0,1f);
            Assert.False(TroopSkillCutIn.Sample(1.25f));
            Assert.True(TroopSkillCutIn.IsOpen, "The caption fades over the next action");
            ScreenCapture.CaptureScreenshot("Temp/Skill-Map-CaptionTail.png");
            yield return null;
            TroopSkillCutIn.Sample(2f);
            Assert.False(TroopSkillCutIn.IsOpen);
            var cast = new SkillInstance
            {
                master = caster, atkOffsetPoint = System.Array.Empty<int>(),
                skill = new Skill { kind=3, visualType="Strategy", strategyType=(int)StrategyType.Gihou }
            };
            Canvas criticalCanvas;
            using (var playback = SchemePlayback.Begin(cast, cell, SchemeResult.Success, true))
            {
                int calls=0;
                playback.Play(31/60f,()=>calls++);
                yield return null;
                var critical = game.RootCanvas.transform.Find("Scheme critical");
                Assert.NotNull(critical);
                criticalCanvas = critical.GetComponent<Canvas>();
                Assert.True(criticalCanvas && criticalCanvas.enabled);
                ScreenCapture.CaptureScreenshot("Temp/Skill-Map-Scheme.png");
                yield return AdvancePlayerFrames();
                Assert.Zero(calls);
                playback.Play(2f,()=>calls++);
                Assert.AreEqual(1,calls);
            }
            if (criticalCanvas) Assert.False(criticalCanvas.enabled, "Dispose must hide the canvas immediately");
            yield return AdvancePlayerFrames();
            Assert.IsFalse(criticalCanvas, "The original canvas must be destroyed");
            Assert.IsFalse(game.RootCanvas.transform.Find("Scheme critical"));
            // Draw on the actual map without issuing a combat order or
            // attaching a fire to the scenario or save file.
            var ground = scenario.Map.GetCell(MapRender.Instance.mapCamera.look_position);
            Assert.NotNull(ground);
            // Leave space above the cell for the lightning column.
            var camera = MapRender.Instance.mapCamera.camera;
            float closest = float.MaxValue;
            int cx = ground.x, cy = ground.y;
            for (int x = cx-8; x <= cx+8; ++x)
            for (int y = cy-8; y <= cy+8; ++y)
            {
                var candidate = scenario.Map.GetCell(x,y);
                if (candidate == null || !candidate.IsEmpty() || !FogIntel.IsWorldPosVisible(candidate.Position)) continue;
                var pos = camera.WorldToViewportPoint(candidate.Position);
                float distance = (new Vector2(pos.x,pos.y) - new Vector2(.5f,.36f)).sqrMagnitude;
                if (pos.z <= 0 || distance >= closest) continue;
                closest = distance;
                ground = candidate;
            }
            var previousFire = GameSetting.Instance.UseParticleFire;
            GameSetting.Instance.UseParticleFire = true;
            var fire = new FireRender(new Fire { cell = ground });
            try
            {
                Assert.AreSame(fire,fire.MapObject.effectFire);
                yield return new WaitForSecondsRealtime(1);
                Assert.True(fire.IsEffectVisible());
                Assert.IsFalse(fire.MapObject.loadedModel, "No duplicate legacy prefab");
                ScreenCapture.CaptureScreenshot("Temp/Skill-Map-Fire.png");
                yield return null;
                GameSetting.Instance.UseParticleFire = false;
                yield return new WaitForSecondsRealtime(.75f);
                Assert.IsTrue(fire.MapObject.loadedModel, "Retained prefab should load on the same cell");
                Assert.False(fire.UsesParticles);
                ScreenCapture.CaptureScreenshot("Temp/Skill-Map-OriginalFire.png");
                yield return null;
                GameSetting.Instance.UseParticleFire = true;
                yield return AdvancePlayerFrames();
                Assert.True(fire.UsesParticles);
                Assert.IsFalse(fire.MapObject.loadedModel);
                var otherFires = new List<FireRender>();
                try
                {
                    foreach (var neighbour in ground.GetNeighbors())
                        if (neighbour.IsEmpty() && FogIntel.IsWorldPosVisible(neighbour.Position))
                            otherFires.Add(new FireRender(new Fire { cell = neighbour }));
                    Assert.IsNotEmpty(otherFires);
                    yield return new WaitForSecondsRealtime(1.6f);
                    ScreenCapture.CaptureScreenshot("Temp/Skill-Map-FireSpread.png");
                    yield return null;
                }
                finally { foreach (var other in otherFires) other.Clear(); }
                fire.Clear();
                Assert.Greater(SchemeEffects.Shared.DyingFires,0);
                yield return new WaitForSecondsRealtime(.17f);
                ScreenCapture.CaptureScreenshot("Temp/Skill-Map-Embers.png");
                yield return null;
                yield return new WaitForSecondsRealtime(1.9f);
                Assert.Zero(SchemeEffects.Shared.DyingFires);

                var anchor = ground.Position;
                var step = Vector3.ProjectOnPlane(camera.transform.right, Vector3.up).normalized * scenario.Map.GridSize;
                var ball = new FireTrapEvent(BuildingKindType.HellFireBall, anchor, null, 4357);
                ball.Flight(BuildingKindType.HellFireBall, 5, anchor-3*step, anchor-2*step, anchor+step, anchor+2*step);
                ball.Enter(scenario);
                try
                {
                    Assert.False(ball.Sample(scenario, .55f));
                    // The editor may advance two test steps in one rendered frame.
                    // Allow the launch draw call to expire before sampling flight.
                    yield return new WaitForSecondsRealtime(.1f);
                    Assert.False(ball.Sample(scenario, .61f));
                    ScreenCapture.CaptureScreenshot("Temp/Skill-Map-Fireball.png");
                    yield return new WaitForSecondsRealtime(.1f);
                    Assert.False(ball.Sample(scenario, 2f));
                    ScreenCapture.CaptureScreenshot("Temp/Skill-Map-BallImpact.png");
                    yield return new WaitForSecondsRealtime(.1f);
                    Assert.True(ball.Sample(scenario, 0));
                }
                finally { ball.Exit(scenario); }

                var explosion = new FireTrapEvent(BuildingKindType.Fire, anchor, caster.Leader, 4357);
                explosion.Explosion(BuildingKindType.Fire, anchor);
                explosion.Enter(scenario);
                try
                {
                    Assert.False(explosion.Sample(scenario, .72f));
                    yield return null;
                    Assert.False(explosion.Sample(scenario, 1.18f));
                    Assert.True(TroopSkillCutIn.IsOpen);
                    ScreenCapture.CaptureScreenshot("Temp/Skill-Map-Trap.png");
                    yield return null;
                    Assert.False(explosion.Sample(scenario, 2f));
                    ScreenCapture.CaptureScreenshot("Temp/Skill-Map-Blast.png");
                    yield return null;
                    Assert.True(explosion.Sample(scenario, 0));
                    Assert.False(TroopSkillCutIn.IsOpen);
                }
                finally { explosion.Exit(scenario); }
            }
            finally
            {
                fire.Clear();
                GameSetting.Instance.UseParticleFire = previousFire;
            }
            Assert.IsNull(fire.MapObject);
            cast.skill.strategyType = (int)StrategyType.Rakurai;
            using (var lightning = SchemePlayback.Begin(cast,ground,SchemeResult.Success,false))
            {
                var bolt = lightning.Plan.Events.Single(e => e.Kind == SchemeCue.Effect && e.Id == 64);
                Assert.False(lightning.Play(bolt.Ms * .001f + 78.5f/60,()=>{}));
                ScreenCapture.CaptureScreenshot("Temp/Skill-Map-Lightning.png");
                yield return null;
            }
            var building = new BurnTarget { CenterCell = ground, Render = new VisibleFacility(), IsAlive = true };
            var burn = new FireDamageEvent();
            burn.Init(new Fire(), 1, null, building, ignition: cast);
            burn.Enter(scenario);
            Assert.False(burn.Update(scenario, .5f));
            yield return null;
            Assert.True(burn.Update(scenario, 1f));
            Assert.AreEqual(1, building.Hits);
            ScreenCapture.CaptureScreenshot("Temp/Skill-Map-Destruction.png");
            yield return null;
            ScenarioLifecycle.BeginShutdown();
            yield return new ExitPlayMode();
        }

        [Test]
        public void CastAndImpactFramesReachTheMapCamera()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires graphics device");
            using var fx = new SchemeEffects();
            var cam = new GameObject("Scheme camera", typeof(Camera)).GetComponent<Camera>();
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(480, 320, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(480, 320, TextureFormat.RGBA32, false);
            try
            {
                cam.enabled = false;
                cam.targetTexture = target;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.cullingMask = 1 << 30;
                cam.backgroundColor = Color.black;
                cam.orthographic = true;
                cam.orthographicSize = 42;
                cam.transform.position = new Vector3(0, 64, 76);
                cam.transform.LookAt(new Vector3(0, 12, 0));
                foreach (int id in SchemeEffects.Ids)
                {
                    var clip = new SchemeEffects.Clip(new EffectLibrary(), id, new SortedSet<int>());
                    // FX 75 has all 16 smoke quads by tick 3 but their mean
                    // opacity is still 2/255. Sample the largest visible area.
                    var frames = clip.frames.GetData<San11TroopEffect.Sample>();
                    float Area(int tick)
                    {
                        float area = 0;
                        for (int j = clip.starts[tick]; j < clip.starts[tick + 1]; ++j)
                        {
                            var s = frames[j];
                            area += Mathf.Abs(s.width * s.height) * (s.tint >> 24);
                        }
                        return area;
                    }
                    int peak = Enumerable.Range(0, clip.starts.Length - 1).OrderByDescending(Area).First();
                    fx.Draw(id, (peak + .5f) / 60f, Vector3.zero, 1, cam, 30);
                    fx.Flush(cam, 30);
                    cam.Render();
                    RenderTexture.active = target;
                    image.ReadPixels(new Rect(0, 0, 480, 320), 0, 0);
                    IO.File.WriteAllBytes($"Temp/Scheme-{id}.png", image.EncodeToPNG());
                    Assert.Greater(image.GetPixels32().Count(p => p.r + p.g + p.b > 24), 12, $"FX {id}");
                }
            }
            finally
            {
                RenderTexture.active = previous;
                cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(cam.gameObject);
                UnityEngine.Object.DestroyImmediate(image);
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
