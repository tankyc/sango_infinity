using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.Render;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sango.Tests.EditMode
{
    public sealed class FireTrapMapTests
    {
        // Keep simulation events off the scene's top-level queue so that we can
        // inspect them before the next frame starts playing the chain.
        sealed class Capture : RenderEventBase
        {
            public FireTrapEvent Trap;
            public FireDamageEvent Hit;
            public override void AddChild(IRenderEventBase child)
            {
                if (child is FireTrapEvent trap) Trap = trap;
                if (child is FireDamageEvent hit) Hit = hit;
                base.AddChild(child);
            }
        }

        sealed class PlayerCaster : Troop
        {
            public override bool IsPlayerControl => true;
        }

        // Source, ball, two open cells, seed, earthwork. Reserve both end
        // rings so no existing unit or structure can take damage in either run.
        static Cell[] FindLine(Scenario s)
        {
            var view = MapRender.Instance.mapCamera;
            var center = s.Map.GetCell(view.look_position);
            Assert.NotNull(center);
            bool Free(Cell c) => c != null && c.IsEmpty() && c.fire == null &&
                !c.IsInterior && c.TerrainType?.moveable == true && !c.IsWater;
            Cell[] best = null;
            float score = float.MaxValue;
            for (int x = center.x - 10; x <= center.x + 10; ++x)
            for (int y = center.y - 10; y <= center.y + 10; ++y)
            for (int dir = 0; dir < 6; ++dir)
            {
                var line = new Cell[6];
                var c = s.Map.GetCell(x, y);
                float distance = 0;
                for (int i = 0; i < line.Length; ++i)
                {
                    if (!Free(c) || !FogIntel.IsWorldPosVisible(c.Position)) break;
                    var p = view.camera.WorldToViewportPoint(c.Position);
                    if (p.z <= 0 || p.x < .05f || p.x > .95f || p.y < .12f || p.y > .85f) break;
                    distance += (new Vector2(p.x, p.y) - new Vector2(.5f, .43f)).sqrMagnitude;
                    line[i] = c;
                    c = c.GetNeighbor(dir);
                }
                if (line[5] == null || distance >= score || line[0].DirectionTo(line[1]) != dir) continue;
                if (!line[4].GetNeighbors().All(Free) || !line[0].GetNeighbors().All(Free)) continue;
                best = line;
                score = distance;
            }
            Assert.NotNull(best, "No unobstructed line for the two visible traps");
            return best;
        }

        static Building Place(Scenario s, Cell cell, BuildingKindType kind)
        {
            var type = s.GetObject<BuildingType>((int)kind);
            Assert.NotNull(type);
            Assert.AreEqual(0, type.radius);
            Assert.True(cell.IsEmpty());
            var b = s.Add(new Building
            {
                BuildingType = type, x = cell.x, y = cell.y, IsAlive = true,
                isComplate = true, durability = kind == BuildingKindType.Wall ? 1 : type.durabilityLimit
            });
            b.Init(s);
            Assert.AreSame(b, cell.building);
            return b;
        }

        [UnityTest]
        public IEnumerator FireballIgnitesSeedAndDestroysEarthworkOnTheMap()
        {
            yield return new EnterPlayMode();
            if (!UnityEngine.Object.FindObjectOfType<GameStart>())
                yield return UnityEngine.SceneManagement.SceneManager.LoadSceneAsync("Game");
            for (int i = 0; i < 180 && Window.Instance.GetWindow("window_start")?.ugui_instance == null; ++i)
                yield return null;

            var s = new Scenario(Sango.Path.FindFile("Scenario/Scenario.json"));
            static void Pause(Scenario scenario) => scenario.PauseTrunCount = scenario.Info.turnCount;
            GameEvent.OnWorldLoadStart += Pause;
            try { Scenario.StartScenario(s); }
            finally { GameEvent.OnWorldLoadStart -= Pause; }
            bool previous = GameSetting.Instance.UseParticleFire;
            var footprint = new HashSet<Cell>();
            try
            {
                float deadline = Time.realtimeSinceStartup + 15;
                while (SeasonTransition.Blocking && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.False(SeasonTransition.Blocking);
                yield return new WaitForSecondsRealtime(1);
                Assert.False(MapRender.Instance.IsTopView);
                var line = FindLine(s);
                footprint.UnionWith(line);
                footprint.UnionWith(line[4].GetNeighbors());
                footprint.UnionWith(line[0].GetNeighbors());

                GameSetting.Instance.UseParticleFire = false;
                var ball = Place(s, line[1], BuildingKindType.FireBall);
                var seed = Place(s, line[4], BuildingKindType.Fire);
                var wall = Place(s, line[5], BuildingKindType.Wall);
                Assert.True(BuildingTrapEffect.CanTrigger(ball) && BuildingTrapEffect.CanTrigger(seed));
                Assert.False(wall.IsCityBase() || BuildingTrapEffect.CanTrigger(wall));
                var targets = new[] { ball, seed, wall };
                bool Visible(Building b) => b.Render?.IsEffectVisible() == true;
                for (int i = 0; i < 120 && !targets.All(Visible); ++i) yield return null;
                Assert.True(targets.All(Visible));
                var q = new Capture { IsDone = true };
                q.LockDepends();
                try
                {
                    Assert.True(ball.ChangeDurability(-10, new Fire { srcCell = line[0], cell = line[1] }, false));
                }
                finally { q.ReleaseDepends(); }
                Assert.True(targets.All(b => !b.IsAlive));
                Assert.True(line.Skip(1).All(c => c.building == null && c.fire != null));
                Assert.NotNull(q.Trap, "The legacy map fire preference must still queue trap effects");
                Assert.True(q.Trap.IsVisible());
                var bursts = q.Trap.Bursts;
                CollectionAssert.AreEqual(new[] { 105, 15, 92 }, bursts.Select(b => b.Effect));
                Assert.AreEqual(3, bursts[0].Cells);
                Assert.AreEqual(line[1].Position, bursts[0].Origin);
                Assert.AreEqual(line[2].Position, bursts[0].From);
                Assert.AreEqual(line[4].Position, bursts[0].To);
                Assert.AreEqual(line[4].Position, bursts[1].Origin);
                Assert.AreEqual(line[5].Position, bursts[2].Origin);
                bool done = false;
                for (int i = 0; i < 120 && !done; ++i)
                {
                    done = q.UpdateInternal(s, .05f);
                    yield return null;
                }
                Assert.True(done && q.Trap.IsInited && q.Trap.IsDone);
                Assert.That(q.Trap.WaitSeconds, Is.InRange(.1f, .1991f));
                Assert.Greater(FireTrapEvent.TailCount, 0, "The flight outlives the blocking delay");
                Assert.False(TroopSkillCutIn.IsOpen);
                // The scene owns the flight and impact tails after the queue
                // unblocks. Do not sample the completed trap a second time.
                yield return new WaitForSecondsRealtime(.25f);
                ScreenCapture.CaptureScreenshot("Temp/Skill-Map-TrapChain.png");
                yield return new WaitForSecondsRealtime(.25f);
                ScreenCapture.CaptureScreenshot("Temp/Skill-Map-TrapChainImpact.png");
                yield return new WaitForSecondsRealtime(1.4f);
                Assert.Zero(FireTrapEvent.TailCount);
                foreach (var c in footprint) c.fire?.Clear();

                // A visible target alone qualifies for the player's opening.
                // Keep the caster outside the scenario's troop/office lists.
                GameSetting.Instance.UseParticleFire = true;
                var other = Place(s, line[0], BuildingKindType.Fire);
                other.durability = 1;
                var caster = new PlayerCaster { cell = line[2], Leader = new Person { headIconID = 17 } };
                for (int i = 0; i < 120 && !Visible(other); ++i) yield return null;
                Assert.True(Visible(other));
                var cast = new SkillInstance
                {
                    master = caster, atkOffsetPoint = System.Array.Empty<int>(),
                    skill = new Skill { kind = 3, visualType = "Strategy", strategyType = (int)StrategyType.Fire }
                };
                var effect = new SetFire();
                effect.Init(Newtonsoft.Json.Linq.JObject.Parse(
                    "{'probability':10000,'values':[3],'weight':[1]}"), cast);
                q = new Capture { IsDone = true };
                q.LockDepends();
                try { effect.Action(line[0]); }
                finally { q.ReleaseDepends(); }
                var fire = line[0].fire;
                Assert.NotNull(fire);
                Assert.AreSame(caster.cell, fire.srcCell);
                Assert.NotNull(q.Hit);
                Assert.AreSame(other, q.Hit.targetBuilding);
                Assert.True(other.IsAlive);
                Assert.False(q.UpdateInternal(s, .05f));
                Assert.False(other.IsAlive);
                Assert.True(TroopSkillCutIn.IsOpen);
                Assert.AreSame(fire, line[0].fire);
                var staged = (FireRender)fire.Render;
                Assert.True(staged.WaitingForTrap);
                done = false;
                for (int i = 0; i < 120 && !done; ++i)
                {
                    yield return null;
                    done = q.UpdateInternal(s, .05f);
                    if (i == 13)
                    {
                        Assert.True(staged.WaitingForTrap);
                        Assert.False(staged.MapObject.visible);
                        ScreenCapture.CaptureScreenshot("Temp/Skill-Map-TrapOpening.png");
                    }
                }
                Assert.True(done && q.Hit.IsDone);
                Assert.False(TroopSkillCutIn.Blocking);
                Assert.False(staged.WaitingForTrap);
                yield return new WaitForSecondsRealtime(.18f);
                ScreenCapture.CaptureScreenshot("Temp/Skill-Map-TrapDetonation.png");
                yield return null;
                deadline = Time.realtimeSinceStartup + 2;
                while (TroopSkillCutIn.IsOpen && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.False(TroopSkillCutIn.IsOpen);
            }
            finally
            {
                GameSetting.Instance.UseParticleFire = previous;
                if (Scenario.Cur == s)
                {
                    foreach (var c in footprint)
                    {
                        c.building?.OnFall(null);
                        c.fire?.Clear();
                    }
                    ScenarioLifecycle.BeginShutdown();
                }
            }
            yield return new ExitPlayMode();
        }
    }
}
