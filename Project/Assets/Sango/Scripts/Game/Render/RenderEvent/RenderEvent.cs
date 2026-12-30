using Sango.Core;
using System.Collections.Generic;
using System.Text;

namespace Sango.Render
{
    public class RenderEvent : Singleton<RenderEvent>
    {
        Queue<IRenderEventBase> eventQueue = new Queue<IRenderEventBase>();
        Stack<IRenderEventBase> listenerStack = new Stack<IRenderEventBase>();
        int generation;
        public void PushDepends(IRenderEventBase renderEventBase)
        {
            listenerStack.Push(renderEventBase);
        }
        public void PopDepends(IRenderEventBase renderEventBase)
        {
            if (!listenerStack.TryPeek(out var owner)) return;
            if (renderEventBase != owner)
            {
                Sango.Log.Error("栈不一致!!!");
                return;
            }
            listenerStack.Pop();
        }

        internal IRenderEventBase CurEvent { get; private set; }

        /// <summary>待处理事件数（不含已处理但尚未清理的）</summary>
        public int EventCount => eventQueue.Count;

        public T Create<T>() where T : IRenderEventBase, new()
        {
            return new T();
        }

        /// <summary>
        /// 清空待播事件与事件池（读档 / 回主菜单时调用）。
        ///
        /// 不清的后果：旧剧本的事件会留在队列里，新剧本第一次 Run 会把它当成
        /// "已经 Enter 过"的对象继续 Update —— 目标是旧剧本的部队 / 城池，
        /// 表现为"读档后莫名播上一次的动画，或者直接卡住"。
        /// </summary>
        public void Reset()
        {
            generation++;
            FireTrapEvent.CancelAll();
            TroopSkillCutIn.Close();
            SchemePlayback.CancelAll();
            SkillTimelineInstance.ReleaseMapEffects();
            TroopCast.CancelAll();
            Workshop.BattlePerformance.CancelAll();
            eventQueue.Clear();
            listenerStack.Clear();
            CurEvent = null;
            // 武将登场传闻的"每回合每州仅提示一次"是静态运行期状态，
            // 不清的话新剧本会继承上一局的记录（TurnCount 都从 0 起算会误判）。
            PersonValidEvent.ResetNotifiedCache();
        }

        /// <summary>
        /// 添加到当前队列或者添加进依赖父节点
        /// </summary>
        /// <param name="renderEvent"></param>
        public void Add(IRenderEventBase renderEvent)
        {
            IRenderEventBase dest;
            if (listenerStack.TryPeek(out dest))
            {
                dest.AddChild(renderEvent);
            }
            else
            {
                eventQueue.Enqueue(renderEvent);
            }
        }

        public bool Update(Scenario scenario, float deltaTime)
        {
            FireTrapEvent.UpdateTails(scenario, deltaTime);
            while (eventQueue.Count > 0)
            {
                var current = eventQueue.Peek();
                CurEvent = current;
                if (!Advance(current, scenario, deltaTime))
                    return false;
                eventQueue.Dequeue();
                CurEvent = null;
            }
            return true;
        }

        // 顶层与子队列共用。Reset 可能发生在回调中，旧栈帧不能再推进新剧本。
        internal bool Advance(IRenderEventBase current, Scenario scenario, float deltaTime)
        {
            int version = generation;
            try
            {
                if (!current.IsInited)
                {
                    current.IsInited = true;
                    current.LockDepends();
                    try { current.Enter(scenario); }
                    finally { if (version == generation) current.ReleaseDepends(); }
                }
                if (version != generation || !current.UpdateInternal(scenario, deltaTime))
                    return false;
            }
            catch (System.Exception e)
            {
                Sango.Log.Error($"演出 {current.GetType().Name} 执行失败：{e}");
            }

            if (version != generation) return false;
            try { current.Exit(scenario); }
            catch (System.Exception e) { Sango.Log.Error($"演出 {current.GetType().Name} 退出失败：{e}"); }
            return version == generation;
        }

        public string Dump()
        {
            StringBuilder stringBuilder = new StringBuilder();
            stringBuilder.AppendLine($"GameController.Enabled ={GameController.Instance.Enabled}");
            stringBuilder.AppendLine(GameSystemManager.Instance.Dump());
            stringBuilder.AppendLine($"CurrentCommand  ={GameSystemManager.Instance.CurrentCommand?.GetType()}");
            if (CurEvent != null)
            {
                stringBuilder.AppendLine($"Cur:{CurEvent.GetType()}->{CurEvent.IsDone}");
                stringBuilder.AppendLine(", Count:" + EventCount);
                IRenderEventBase [] renderEventBase_all = eventQueue.ToArray();
                for (int i = 0; i < renderEventBase_all.Length; i++)
                {
                    IRenderEventBase renderEventBase = renderEventBase_all[i];
                    stringBuilder.Append($", ({i}):{renderEventBase.GetType()} ->{renderEventBase.IsDone}");
                }
            }
            else
            {
                stringBuilder.Append("无!!");
            }
            //stringBuilder.AppendLine("dependsEvent:");
            //for (int i = 0; i < listenerStack.Count; ++i)
            //{
            //    IRenderEventBase renderEventBase = listenerStack[i];
            //    stringBuilder.Append($", ({i}):{renderEventBase.GetType()} ->{renderEventBase.IsDone}");
            //}

            stringBuilder.AppendLine($"GameController.KeyboardMoveEnabled ={GameController.Instance.KeyboardMoveEnabled}");
            stringBuilder.AppendLine($"GameController.RotateViewEnabled ={GameController.Instance.RotateViewEnabled}");
            stringBuilder.AppendLine($"GameController.BorderMoveViewEnabled ={GameController.Instance.BorderMoveViewEnabled}");
            stringBuilder.AppendLine($"GameController.ZoomViewEnabled ={GameController.Instance.ZoomViewEnabled}");
            stringBuilder.AppendLine($"GameController.DragMoveViewEnabled ={GameController.Instance.DragMoveViewEnabled}");
            return stringBuilder.ToString();
        }
    }
}
