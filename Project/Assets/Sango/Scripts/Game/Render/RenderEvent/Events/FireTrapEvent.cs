using System.Collections.Generic;
using Sango.Core;
using Sango.Core.San11;
using UnityEngine;

namespace Sango.Render
{
    // One queued performance per trap chain. All damage, propagation and
    // building removal have already been decided by BuildingTrapEffect.
    internal sealed class FireTrapEvent : RenderEventBase
    {
        internal const float OpeningSeconds = 1.5f;
        internal const int Impact = 108;

        internal readonly struct Burst
        {
            internal readonly int Effect, LaunchSound, ImpactSound, Cells;
            internal readonly float Start, Travel;
            internal readonly Vector3 Origin, From, To, Launch, Landing;

            internal Burst(float start, int effect, int sound, int impact, int cells,
                Vector3 origin, Vector3 from, Vector3 previous, Vector3 to)
            {
                Start = start;
                Effect = effect;
                LaunchSound = sound;
                ImpactSound = impact;
                Cells = cells;
                Travel = cells > 1 ? (cells - 1) * .25f : 0;
                Origin = origin;
                From = from;
                To = to;
                Launch = from - origin;
                Landing = to - previous;
            }

            // 596751..59683E -> 56158F -> 443550. Use the two actual
            // one-cell displacements, including their terrain height deltas.
            internal Vector3 Position(float t)
            {
                t = Mathf.Clamp01(t);
                float s = 1 - t;
                return From + (To - From) * (t * t * (3 - 2 * t))
                    + (Launch * s - Landing * t) * (t * s);
            }

            internal Quaternion Heading(float t)
            {
                // 5612A0 orients the last matrix along the displacement.
                var direction = t <= 0 ? Launch : Position(t) - Position(t - 1 / (60 * Travel));
                return direction.sqrMagnitude > 1e-10f ? Quaternion.LookRotation(direction) : Quaternion.identity;
            }
        }

        readonly List<Burst> bursts = new();
        readonly List<(float start, FireRender fire)> ignitions = new();
        readonly List<(float start, TrapHitReaction reaction)> hits = new();
        static readonly List<FireTrapEvent> tails = new();
        static readonly HashSet<FireTrapEvent> active = new();
        readonly BuildingKindType first;
        readonly Person officer;
        readonly bool presenterVisible;
        readonly Vector3 origin;
        readonly uint seed;
        TroopSchemePresentation.VisualRolls rolls;
        float cursor, time, end, previous = -1;
        bool ownsFlat, continueAfterExit;
        int nextIgnition, flatVersion;
        internal IReadOnlyList<Burst> Bursts => bursts;
        internal bool HasWork => officer != null || bursts.Count > 0 || hits.Count > 0;
        internal float WaitSeconds => cursor;
        internal static int TailCount => tails.Count;

        internal static bool InView(Vector3 point, Camera camera)
        {
            if (!camera || !FogIntel.IsWorldPosVisible(point)) return false;
            var p = camera.WorldToViewportPoint(point);
            return p.z > 0 && p.x >= 0 && p.x <= 1 && p.y >= 0 && p.y <= 1;
        }

        internal void Ignition(FireRender fire) => ignitions.Add((cursor, fire));

        internal void StageFires()
        {
            foreach (var ignition in ignitions) ignition.fire.Defer(this);
        }

        void RevealThrough(float seconds)
        {
            while (nextIgnition < ignitions.Count && ignitions[nextIgnition].start <= seconds)
                ignitions[nextIgnition++].fire.Reveal(this);
        }

        // 5978D9, 5978FD and 597EBE. Secondary hits use the current time of
        // the breadth-first traversal without extending its blocking interval.
        internal void Hit(Troop target) => hits.Add((cursor, new TrapHitReaction(target)));
        internal void Immunity(Vector3 point, bool fireDeity) =>
            bursts.Add(new Burst(cursor, fireDeity ? 86 : -1, 97, -1, 0, point, point, point, point));
        internal void Destruction(Vector3 point) =>
            bursts.Add(new Burst(cursor, 92, 59, -1, 0, point, point, point, point));

        // 598004. A ship still detonates, but has no flat picture or fanfare.
        internal static int Opening(BuildingKindType kind) => kind switch
        {
            BuildingKindType.Fire or BuildingKindType.FireBall => 121,
            BuildingKindType.HellFire or BuildingKindType.HellFireBall => 122,
            BuildingKindType.Inferno or BuildingKindType.InfernoBall => 123,
            _ => -1
        };

        internal FireTrapEvent(BuildingKindType first, Vector3 origin, Person officer, uint seed,
            bool presenterVisible = true)
        {
            this.first = first;
            this.origin = origin;
            this.officer = officer;
            this.presenterVisible = presenterVisible;
            this.seed = seed;
            if (officer != null && Opening(first) >= 0) cursor = OpeningSeconds;
        }

        // 597C38 / 597CD0. Only radial traps delay the next BFS entry.
        internal void Explosion(BuildingKindType kind, Vector3 point)
        {
            int sound = San11Sound.TrapImpact(kind);
            if (sound < 0) return;
            bursts.Add(new Burst(cursor, 15, sound, -1, 0, point, point, point, point));
            rolls ??= new TroopSchemePresentation.VisualRolls(seed);
            cursor += (100 + rolls.Next(100)) * .001f;
        }

        // 59672E, 56121A..56123C, 561543. Shot numbers 9..11 are not FX ids.
        internal void Flight(BuildingKindType kind, int cells,
            Vector3 trap, Vector3 from, Vector3 previousCell, Vector3 to)
        {
            int shot = San11Sound.FireballShot(kind);
            if (cells <= 1 || shot < 0) return;
            var sound = TroopCast.ProjectileSounds(shot);
            bursts.Add(new Burst(cursor, 105 + shot - 9, sound.launch, sound.impact,
                cells, trap, from, previousCell, to));
        }

        public override bool IsVisible()
        {
            if (MapRender.Instance.IsTopView) return false;
            if (officer != null && FogIntel.IsWorldPosVisible(origin)) return true;
            // Flight was admitted by any visible cell along the path. Each
            // particle and its sounds are still checked at their own position.
            foreach (var b in bursts)
                if (b.Cells > 1 || FogIntel.IsWorldPosVisible(b.Origin)) return true;
            return hits.Count > 0;
        }

        public override void Enter(Scenario scenario)
        {
            if (!IsVisible())
            {
                IsDone = true;
                return;
            }

            active.Add(this);
            int flat = Opening(first);
            if (officer != null && FogIntel.IsWorldPosVisible(origin))
            {
                // 596096 checks the speaker's own cell separately from the banner.
                if (presenterVisible) San11Sound.Voice(officer, 51);
                if (flat >= 0)
                {
                    San11Sound.Play(San11Sound.TrapCutIn(first));
                    TroopSkillCutIn.Show(flat, 0, OpeningSeconds);
                    ownsFlat = TroopSkillCutIn.IsOpen;
                    flatVersion = TroopSkillCutIn.Version;
                }
            }
            else if (officer != null && flat >= 0) time = OpeningSeconds;

            end = cursor;
            foreach (var hit in hits) end = Mathf.Max(end, hit.start + TrapHitReaction.Duration);
            var fx = SchemeEffects.Shared;
            foreach (var b in bursts)
            {
                float duration = b.Effect < 0 ? 0 : fx.Duration(b.Effect, travelCells: b.Cells);
                if (b.Cells > 1) duration = Mathf.Max(duration, b.Travel + fx.Duration(Impact));
                end = Mathf.Max(end, b.Start + duration);
            }
        }

        public override bool Update(Scenario scenario, float deltaTime)
        {
            if (IsDone || (previous >= 0 && Input.GetMouseButtonDown(0))) return IsDone = true;
            if (Sample(scenario, deltaTime)) return IsDone = true;
            // 596020 waits only for the opening and the short radial pauses.
            // 5616D0 submits a projectile to the scene and returns immediately.
            if (previous < cursor) return false;
            continueAfterExit = true;
            return IsDone = true;
        }

        internal bool Sample(Scenario scenario, float deltaTime)
        {
            if (!IsVisible()) return true;
            RevealThrough(time);
            if (flatVersion != TroopSkillCutIn.Version) ownsFlat = false;
            if (ownsFlat)
            {
                TroopSkillCutIn.Sample(time);
                ownsFlat = TroopSkillCutIn.IsOpen;
            }
            Camera camera = Camera.main;
            var fx = SchemeEffects.Shared;
            float scale = (scenario?.Map?.GridSize ?? 20f) / 20f;
            foreach (var hit in hits)
            {
                float age = time - hit.start;
                if (age >= 0 && age < TrapHitReaction.Duration)
                    hit.reaction.Sample(age, camera, scale);
                else if (age >= TrapHitReaction.Duration && previous < hit.start + TrapHitReaction.Duration)
                    hit.reaction.Release();
            }
            foreach (var b in bursts)
            {
                float age = time - b.Start;
                if (age < 0) break;
                if (previous < b.Start && FogIntel.IsWorldPosVisible(b.From))
                    San11Sound.Play(b.LaunchSound);
                if (b.Cells == 0)
                {
                    if (b.Effect >= 0) fx.Draw(b.Effect, age, b.Origin, scale, camera, 0);
                    continue;
                }
                float t = Mathf.Min(1, age / b.Travel);
                var heading = b.Heading(t);
                fx.Draw(b.Effect, age, b.Position(t), scale, camera, 0, heading, travelCells: b.Cells);
                if (time < b.Start + b.Travel) continue;
                if (previous < b.Start + b.Travel && FogIntel.IsWorldPosVisible(b.To))
                    San11Sound.Play(b.ImpactSound);
                fx.Draw(Impact, age - b.Travel, b.To, scale, camera, 0, heading);
            }
            if (camera) fx.Flush(camera, 0);
            previous = time;
            time += deltaTime;
            return previous >= end && !ownsFlat;
        }

        public override void Exit(Scenario scenario)
        {
            RevealThrough(float.PositiveInfinity);
            ignitions.Clear();
            if (continueAfterExit) tails.Add(this);
            else Finish();
        }

        void Finish()
        {
            if (ownsFlat && flatVersion == TroopSkillCutIn.Version) TroopSkillCutIn.Close();
            ownsFlat = false;
            foreach (var hit in hits) hit.reaction.Release();
            hits.Clear();
            active.Remove(this);
        }

        internal static void UpdateTails(Scenario scenario, float deltaTime)
        {
            for (int i = tails.Count - 1; i >= 0; --i)
            {
                var show = tails[i];
                try
                {
                    if (!show.Sample(scenario, deltaTime)) continue;
                }
                catch (System.Exception e) { Debug.LogException(e); }
                tails.RemoveAt(i);
                show.Finish();
            }
        }

        internal static void CancelAll()
        {
            FireRender.CancelStaging();
            tails.Clear();
            if (active.Count == 0) return;
            foreach (var show in new List<FireTrapEvent>(active)) show.Finish();
        }
    }
}
