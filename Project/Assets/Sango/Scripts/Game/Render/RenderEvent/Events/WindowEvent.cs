using Sango.Core;

namespace Sango.Render
{
    public class WindowEvent : RenderEventBase
    {
        public string windowName;
        public object[] args;

        UGUIWindow.OpenSession session;

        public void Init(string windowName, object[] args)
        {
            this.windowName = windowName;
            this.args = args;
            IsDone = false;
        }
        public override void Enter(Scenario scenario)
        {
            WaitFor(Window.Instance.Open(windowName, args));
        }

        protected void WaitFor(Window.WindowInterface window)
        {
            session = new UGUIWindow.OpenSession(window?.ugui_instance);
            IsDone = !session.IsOpen;
        }

        public override bool Update(Scenario scenario, float deltaTime)
        {
            if (!session.IsOpen) IsDone = true;
            return IsDone;
        }
    }
}
