using System;
using Sango.Core;
using Sango.Core.San11;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Sango.Render
{
    // Command 27 (5881C0). The two waits end independently of particle lifetime.
    internal sealed class SeasonClock
    {
        const int Cover = SeasonParticles.Rate;
        const int Release = Cover + SeasonParticles.Rate*800/1000;
        double time;
        internal int Frame => (int)(time*SeasonParticles.Rate + 1e-5);
        internal bool Covered => Frame >= Cover;
        internal bool Blocking => Frame < Release;

        internal bool Advance(float seconds, bool skip)
        {
            bool wasCovered = Covered;
            if (skip && Blocking)
                time = (wasCovered ? Release : Cover)/(double)SeasonParticles.Rate;
            else
                time += seconds;
            if (wasCovered || !Covered) return false;
            // Even a load hitch must not jump over the covered frame.
            time = 1;
            return true;
        }
    }

    internal sealed class SeasonTransition : IDisposable
    {
        static SeasonTransition current;
        readonly Scenario owner;
        readonly SeasonParticles particles;
        readonly SeasonClock clock = new();
        System.Action commit;
        CanvasGroup hud;
        float hudAlpha;
        bool addedGroup;
        EventSystem input;
        bool hidden, started;

        internal static bool Blocking => current != null && current.clock.Blocking;
        internal static bool CanPlay(Scenario scenario) =>
            !scenario.useThreadRun && Application.isPlaying && scenario == Scenario.Cur &&
            !Sango.Tools.MapEditor.IsEditOn && Game.Instance.RootCanvas && Game.Instance.UIRoot;

        internal static bool CrossesSeason(int month,int day) =>
            day + 10 > 30 && GameDefine.SeasonInMonth[month-1] != GameDefine.SeasonInMonth[month%12];

        // 5A24B9 initializes the environment to spring. Loading a different
        // quarter changes only presentation, never the date or quarterly events.
        internal static void EnterMap(Scenario scenario)
        {
            var season = scenario.CurSeason;
            if (MapRender.Instance.curSeason == (int)season) return;
            void Apply()
            {
                MapRender.Instance.ChangeSeason((int)season);
                GameMedia.Instance.PlaySeasonSfx(season);
            }
            if (!Begin(scenario,season,Apply)) Apply();
        }

        internal static bool Begin(Scenario scenario,SeasonType target,System.Action onCovered)
        {
            if (!CanPlay(scenario)) return false;
            if (Blocking) return true;
            Cancel();
            try
            {
                current = new SeasonTransition(scenario,target,onCovered);
                current.Hide();
                return true;
            }
            catch (Exception e)
            {
                Cancel();
                Debug.LogWarning("换季特效不可用，直接更新地图。" + e.Message);
                return false;
            }
        }

        SeasonTransition(Scenario scenario,SeasonType target,System.Action onCovered)
        {
            owner = scenario;
            commit = onCovered;
            particles = new SeasonParticles(new EffectLibrary(),target,Game.Instance.RootCanvas);
        }

        void Hide()
        {
            hidden = true;
            input = EventSystem.current;
            if (input) input.enabled = false;
            // Turning off only the root Canvas leaves independently sorted
            // child windows on screen. Keep the camera and UI layout running.
            var root = Game.Instance.UIRoot;
            addedGroup = !root.TryGetComponent(out hud);
            if (addedGroup) hud = root.gameObject.AddComponent<CanvasGroup>();
            hudAlpha = hud.alpha;
            hud.alpha = 0;
            MapHeadbarManager.SetSeasonHidden(true);
            MapLabelRenderer.SetSeasonHidden(true);
        }

        void Restore()
        {
            if (!hidden) return;
            hidden = false;
            MapHeadbarManager.SetSeasonHidden(false);
            MapLabelRenderer.SetSeasonHidden(false);
            if (hud)
            {
                hud.alpha = hudAlpha;
                if (addedGroup) San11Renderer.Free(hud);
            }
            if (input) input.enabled = true;
        }

        internal static bool Tick()
        {
            var active = current;
            if (active == null) return false;
            if (active.owner != Scenario.Cur)
            {
                Cancel();
                return false;
            }

            bool waiting = active.clock.Blocking;
            bool skip = waiting && (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1));
            // The first delta can include synchronous scenario or texture loading.
            float delta = active.started ? Time.unscaledDeltaTime : 0;
            active.started = true;
            if (active.clock.Advance(delta,skip))
            {
                // Take the callback before invoking it. Season listeners can
                // queue a dialog, pause the game, or close the scenario.
                var apply = active.commit;
                active.commit = null;
                try { apply(); }
                catch { Cancel(); throw; }
                if (current != active || active.owner != Scenario.Cur) return true;
            }
            if (!active.clock.Blocking && waiting)
            {
                active.Restore();
                GameController.Instance.ResetInputState();
            }
            if (active.clock.Frame >= active.particles.Duration) Cancel();
            else
            {
                try { active.particles.Draw(active.clock.Frame); }
                catch (Exception e)
                {
                    // A lost canvas must not strand the turn at TurnEnd.
                    var pending = active.commit;
                    Cancel();
                    Debug.LogWarning("换季特效中断。" + e.Message);
                    pending?.Invoke();
                }
            }
            return waiting;
        }

        internal static void Cancel()
        {
            var previous = current;
            current = null;
            previous?.Dispose();
        }

        public void Dispose()
        {
            commit = null;
            Restore();
            particles.Dispose();
        }
    }
}
