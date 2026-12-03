using Sango.Core.Tools;
using System.Collections.Generic;

namespace Sango.Core
{
    public abstract class TroopTrigger : Trigger
    {
        public Troop Troop;
        public Troop DestTroop;
        public Force Force;
        public OverrideData<int> valueOverride;
        public override OverrideData<int> ValueOverride => valueOverride;

        /// <summary>
        /// 本次事件里"正在行动"的部队（仅在触发器回调期间有值）。
        ///
        /// 【为什么需要】装配在势力技法上时 <see cref="Troop"/> 为空，只有 <see cref="Force"/>，
        /// 而 <see cref="ActionTroop"/> 旧实现恒取 Troop，导致势力级"每回合回气"这类
        /// 触发器 + 效果配置拿到 null 后静默失效。
        /// 触发器在自己的回调里把当前部队写进来，回调结束再清空，等价于"本次事件的行动方"。
        /// </summary>
        protected Troop activeTroop;
        protected Troop CurrentTroop => activeTroop != null ? activeTroop : Troop;

        public override Troop ActionTroop => CurrentTroop;
        public override Troop TargetTroop => DestTroop;
        public override Cell ActionCell => CurrentTroop != null ? CurrentTroop.cell : null;
        public override Cell TargetCell => DestTroop != null ? DestTroop.cell : null;
        public override City ActionCity => CurrentTroop != null ? CurrentTroop.BelongCity : null;
        public override City TargetCity => DestTroop != null ? DestTroop.BelongCity : null;
        public override Corps ActionCorps => CurrentTroop != null ? CurrentTroop.BelongCorps : null;
        public override Corps TargetCorps => DestTroop != null ? DestTroop.BelongCorps : null;
        public override Force ActionForce => Force != null ? Force : (CurrentTroop != null ? CurrentTroop.BelongForce : null);
        public override Force TargetForce => DestTroop != null ? DestTroop.BelongForce : null;
        public override Fire ActiveFire => CurrentTroop != null && CurrentTroop.cell != null ? CurrentTroop.cell.fire : null;
        public override Fire TargetFire => DestTroop != null && DestTroop.cell != null ? DestTroop.cell.fire : null;
        public override object ActionObject => CurrentTroop;
        public override object TargetObject => DestTroop;

        public override void Init(TriggerCall call, params SangoObject[] sangoObjects)
        {
            base.Init(call, sangoObjects);
            Troop = sangoObjects[0] as Troop;
            if(Troop == null)
            {
                Force = sangoObjects[0] as Force;
            }
        }

        public virtual bool CheckForceTroop(Troop troop)
        {
            if (Troop != null && Troop != troop) return false;
            if (Force != null && Force != troop.BelongForce) return false;
            return true;
        }
    }
}
