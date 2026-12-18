using Sango.UI;

namespace Sango.Core.Player
{
    [GameSystem]
    public class PlayerDoTroopAI : GameSystem
    {

        public override void Init()
        {
            GameEvent.OnRightMouseButtonContextMenuShow += OnRightMouseButtonContextMenuShow;
        }

        public override void Clear()
        {
            GameEvent.OnRightMouseButtonContextMenuShow -= OnRightMouseButtonContextMenuShow;
        }

        /// <summary>
        /// 是否存在可执行的委任部队：
        /// 当前行动势力下存在存活、未行动且带有任务（missionType > 0）的部队。
        ///
        /// 该属性同时用于右键菜单项「委任部队行动」与界面 autoRunButton 的可用状态，
        /// 两者保持同一判定口径。
        /// </summary>
        public bool IsValid
        {
            get
            {
                Scenario scenario = Scenario.Cur;
                if (scenario == null || scenario.troopsSet == null)
                    return false;

                Force force = scenario.CurRunForce;
                if (force == null || !force.IsPlayer)
                    return false;

                for (int i = 0; i < scenario.troopsSet.Count; ++i)
                {
                    var c = scenario.troopsSet[i];
                    if (c != null && c.IsAlive && c.BelongForce == force && !c.ActionOver && c.missionType > 0)
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        protected virtual void OnRightMouseButtonContextMenuShow(IContextMenuData menuData)
        {
            menuData.Add("委任部队行动", 10, null, OnClickMenuItem, IsValid);
        }

        protected virtual void OnClickMenuItem(IContextMenuItem contextMenuItem)
        {
            ContextMenu.CloseAll();
            GameSystemManager.Instance.Push(this);
        }

        public override void OnEnter()
        {
            
        }

        public override void OnDestroy()
        {

        }

        public override void Update()
        {
            base.Update();
            Force force = Scenario.Cur.CurRunForce;
            Scenario scenario = Scenario.Cur;
            for (int i = 0; i < scenario.troopsSet.Count; ++i)
            {
                var c = scenario.troopsSet[i];
                if (c != null && c.IsAlive && c.BelongForce == force && !c.ActionOver && c.missionType > 0)
                {
                    if (!c.DoAI(scenario))
                        return;
                    c.Render?.UpdateRender();
                }
            }
            Done();
        }

        public override void HandleEvent(CommandEventType eventType, Cell cell, UnityEngine.Vector3 clickPosition, bool isOverUI)
        {

        }
    }
}
