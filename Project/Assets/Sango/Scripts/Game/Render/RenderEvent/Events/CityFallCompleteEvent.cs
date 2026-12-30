using Sango.Core;

namespace Sango.Render
{
    public class CityFallCompleteEvent : WindowEvent
    {
        public City city;
        bool paused;

        public override void Enter(Scenario scenario)
        {
            IsDone = false;
            WaitFor(Window.Instance.Open("window_city_complete", city.Name));
            if (IsDone) return;
            GameMedia.Instance.PauseBgm();
            paused = true;
            GameMedia.Instance.PlaySfx(57);
            Sango.Core.San11.San11Sound.Play(123);
            Sango.Core.San11.San11Sound.Play(25);
        }

        public override void Exit(Scenario scenario)
        {
            if (paused) GameMedia.Instance.ResumeBgm();
            paused = false;
        }
    }
}
