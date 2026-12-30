using Sango.UI;

namespace Sango.Render
{
    // The render queue owns the only cut-in window. Use the event clock so
    // pause, acceleration and scene teardown affect the image and cues together.
    internal static class TroopSkillCutIn
    {
        internal const float TacticSeconds = Core.San11.TroopSchemePresentation.PortraitMs / 1000f;
        static float start, wait, lifetime;
        internal static bool IsOpen { get; private set; }
        internal static int Version { get; private set; }
        internal static bool Blocking { get; private set; }

        static void Block(bool value)
        {
            if (Blocking == value) return;
            Blocking = value;
            bool hide = value || SeasonTransition.Blocking;
            MapHeadbarManager.SetSeasonHidden(hide);
            MapLabelRenderer.SetSeasonHidden(hide);
        }

        internal static void Show(object content, float at, float seconds)
        {
            Close();
            Version++;
            start = at;
            wait = seconds;
            IsOpen = Window.Instance.Open("window_skill_crit", content)?.ugui_instance?.IsOpen == true;
            lifetime = System.Math.Max(wait, UISkillCrit.ParticleSeconds);
            Block(IsOpen);
        }

        internal static bool Sample(float time)
        {
            if (!IsOpen) return false;
            // 648FC0 releases the next action before the last particle expires.
            if (time >= start + lifetime)
            {
                Close();
                return false;
            }
            Block(time < start + wait);
            UISkillCrit.Sample(time - start);
            return Blocking;
        }

        internal static void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            Block(false);
            Window.Instance.Close("window_skill_crit");
        }
    }
}
