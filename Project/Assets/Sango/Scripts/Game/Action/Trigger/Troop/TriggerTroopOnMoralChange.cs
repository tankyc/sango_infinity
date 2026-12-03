using Sango.Core.Tools;

namespace Sango.Core
{
    public class TriggerTroopOnMoralChange : TroopTrigger
    {
        public override void Init(TriggerCall call, params SangoObject[] sangoObjects)
        {
            base.Init(call, sangoObjects);
                GameEvent.OnTroopChangeMorale += OnTroopChangeMorale;
        }

        public override void Clear()
        {
            // 势力宿主时 Troop 为空，旧写法会漏退订，导致旧剧本的动作继续挂在全局事件上。
            GameEvent.OnTroopChangeMorale -= OnTroopChangeMorale;
        }

        public void OnTroopChangeMorale(Troop troop, int value, OverrideData<int> overrideData)
        {
            if (!CheckForceTroop(troop))
                return;

            valueOverride = overrideData;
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
