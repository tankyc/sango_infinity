using Sango.Core.Tools;

namespace Sango.Core
{
    public class TriggerTroopTurnStart : TroopTrigger
    {
        public override void Init(TriggerCall call, params SangoObject[] sangoObjects)
        {
            base.Init(call, sangoObjects);
            GameEvent.OnTroopTurnStart += OnTroopTurnStart;
        }

        public override void Clear()
        {
            GameEvent.OnTroopTurnStart -= OnTroopTurnStart;
        }

        public void OnTroopTurnStart(Troop troop, Scenario scenario)
        {
            if (!CheckForceTroop(troop))
                return;

            // 势力技法的触发器没有具体部队，这里把本次行动部队暴露给效果
            // （TroopChangeMorale 等 targetType = 行动方 的效果靠它取宿主）。
            activeTroop = troop;
            try
            {
                triggerCall?.Invoke(this);
            }
            finally
            {
                activeTroop = null;
            }
        }
    }
}
