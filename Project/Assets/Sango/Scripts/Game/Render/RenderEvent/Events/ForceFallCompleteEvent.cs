using Sango.Core;

namespace Sango.Render
{
    public class ForceFallCompleteEvent : WindowEvent
    {
        public Force force;
        bool paused;

        public override void Enter(Scenario scenario)
        {
            IsDone = false;
            
            string showText = $"{scenario.Info.year}年{scenario.Info.month}月，\n{force.ColorName}势力灭亡了。";
            WaitFor(Window.Instance.Open("window_force_destroy", showText));
            if (IsDone) return;
            GameMedia.Instance.PauseBgm();
            paused = true;
            GameMedia.Instance.PlaySfx(44);
        }

        public override void Exit(Scenario scenario)
        {
            if (paused) GameMedia.Instance.ResumeBgm();
            paused = false;
        }
    }
}
