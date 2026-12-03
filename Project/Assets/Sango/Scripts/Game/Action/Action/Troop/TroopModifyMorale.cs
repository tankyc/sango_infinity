using Sango.Core.Tools;
using Newtonsoft.Json.Linq;

namespace Sango.Core.Action
{
    /// <summary>
    /// 按value修改气力获取  
    /// value： 增加值(万分比) 
    /// modifyType: 0只改变增加值 1只改变减少值
    /// 接入事件：无（容器触发）——由所在「触发器 + 效果」容器的触发器决定时机，单独挂载不生效
    /// </summary>
    public class TroopModifyMorale : TroopActionBase
    {
        int modifyType;
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            modifyType = p.Value<int>("modifyType");
        }

        public override void Clear()
        {

        }

        public override void Execute(Trigger trigger)
        {
            if(trigger == null) return;

            // 归属判定：装配在部队上时要求行动方就是该部队；装配在势力技法上时只校验势力归属。
            // 旧写法 `trigger.ActionTroop != Troop` 在势力宿主下 Troop 为 null、行动方也有值，
            // 判断恒不成立，效果会静默失效。
            Troop owner = trigger.ActionTroop;
            if (owner == null) return;
            if (Troop != null && owner != Troop) return;
            if (Force != null && owner.BelongForce != Force) return;
            if (trigger.ValueOverride == null) return;

            int srcValue = trigger.ValueOverride.Value;
            switch(modifyType)
            {
                case 0:
                    if(srcValue > 0)
                    {
                        srcValue = srcValue * value / 10000;
                        trigger.ValueOverride.Set(srcValue);
                    }
                    break;
                case 1:
                    if (srcValue < 0)
                    {
                        srcValue = srcValue * value / 10000;
                        trigger.ValueOverride.Set(srcValue);
                    }
                    break;
            }
        }
    }
}
