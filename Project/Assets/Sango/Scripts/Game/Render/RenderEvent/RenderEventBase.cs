using Sango.Core;
using System.Collections.Generic;

namespace Sango.Render
{
    public class RenderEventBase : IRenderEventBase
    {
        Queue<IRenderEventBase> eventQueue = new Queue<IRenderEventBase>();

        public virtual bool IsInited { get; set; } = false;
        public virtual bool IsDone { get; set; } = false;
        public virtual bool IsVisible() => true;


        public virtual void Enter(Scenario scenario) { }
        public virtual void Exit(Scenario scenario) { }

        public virtual void LockDepends()
        {
            RenderEvent.Instance.PushDepends(this);
        }
        public virtual void ReleaseDepends()
        {
            RenderEvent.Instance.PopDepends(this);
        }
        public virtual void AddChild(IRenderEventBase child)
        {
            eventQueue.Enqueue(child);
        }
        protected virtual bool UpdateDepends(Scenario scenario, float deltaTime)
        {
            while (eventQueue.Count > 0)
            {
                var current = eventQueue.Peek();
                if (!RenderEvent.Instance.Advance(current, scenario, deltaTime))
                    return false;
                eventQueue.Dequeue();
            }
            return true;
        }
        public virtual bool UpdateInternal(Scenario scenario, float deltaTime)
        {
            // 优先子事件的播放
            if (!UpdateDepends(scenario, deltaTime))
                return false;

            return Update(scenario, deltaTime);
        }

        public virtual bool Update(Scenario scenario, float deltaTime)
        {
            return IsDone;
        }
    }
}
