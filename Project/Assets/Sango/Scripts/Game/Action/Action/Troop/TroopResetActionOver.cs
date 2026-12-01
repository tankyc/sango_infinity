using Sango.Core.Tools;
using Newtonsoft.Json.Linq;

namespace Sango.Core.Action
{
    /// <summary>
    /// 在触发瞬间给部队增加额外行动机会（容器触发）。
    ///
    /// 必须放进「触发器 + 效果」容器的 actionList 内；自身不订阅事件。
    /// 参数：value 增加的次数（默认 1）；mode 0 再行动 / 1 再移动；
    /// kinds 兵种类型过滤；condition 额外条件。
    /// 接入事件：无（容器触发）——由所在「触发器 + 效果」容器的触发器决定时机，单独挂载不生效。
    ///
    /// <para>
    /// 【两种时机语义】不再提供"两者同时"的复合模式：
    /// · mode=0 再行动：行动结束后**可以再行动一次**（移动 + 攻击都开放，
    ///   由玩家自行决定是走位还是出手），走 <c>Troop.ActionOverCount</c>；
    /// · mode=1 再移动：行动结束后**仅可以再移动**（攻击 / 战法 / 计略等菜单被禁），
    ///   走 <c>Troop.MoveRefundCount</c> + <c>Troop.moveOnly</c>。
    /// </para>
    /// </summary>
    public class TroopResetActionOver : TroopTroopActionBase
    {
        /// <summary>
        /// 生效方式：0 再行动（默认）/ 1 再移动。
        /// </summary>
        int mode;

        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            value = 1;
            base.Init(p, sangoObjects);

            // 缺省取 0：p.Value<int>("mode") 在键缺失时返回 0，天然对应"再行动"。
            Newtonsoft.Json.Linq.JToken token = p["mode"];
            mode = token != null ? token.ToObject<int>() : 0;
            if (mode != 0 && mode != 1)
            {
                Sango.Log.Warning($"[再行动] mode={mode} 非法（仅支持 0 再行动 / 1 再移动），已按 0 处理");
                mode = 0;
            }
        }
        public override void Clear()
        {
        }
        public override void Execute(Trigger trigger)
        {
            if (trigger == null) return;

            // 【空引用修复】本 Action 既可能装配在部队上（Troop），也可能装配在势力技法上（Force）。
            // 后者 Troop 字段为 null，原先直接读 Troop.isExtraAction / Troop.LandTroopType 会抛 NullReferenceException。
            // 统一改为从触发事件里取当前部队（ActionTroop），两者都能工作。
            Troop target = trigger.ActionTroop;
            if (target == null) return;

            if (Force != null && target.BelongForce != Force) return;
            if (Troop != null && Troop != target) return;

            // 额外行动不允许再增加二动次数
            if (target.isExtraAction) return;

            if (kinds != null && !kinds.Contains(target.LandTroopType.kind) && !kinds.Contains(target.WaterTroopType.kind))
                return;

            if (condition != null && !condition.Check(new TroopConditionDatabase(target)))
                return;

            // 两种退还方式互斥，按 mode 只写一路：
            //   mode=0 再行动 → ActionOverCount，消费后 isExtraAction=true，移动 + 攻击都开放；
            //   mode=1 再移动 → MoveRefundCount，消费后 moveOnly=true，只保留移动。
            if (mode == 0)
                target.ActionOverCount += value;
            else
                target.MoveRefundCount += value;
        }
    }
}
