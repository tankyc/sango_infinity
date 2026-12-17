using Newtonsoft.Json.Linq;
using System.Collections.Generic;

namespace Sango.Core.Action
{
    /// <summary>
    /// 势力加成修改型 Action 的公共基类。
    /// <para>
    /// 配置格式（写在 Techniques.json / Features.json 的 effects 数组里）：
    /// <code>{ "class": "ForceChangeTroopsLimit", "value": 3000 }</code>
    /// 兵种类效果可附加 <c>"kinds": [2, 3]</c>；未配置 kinds 时写入 kind=0（全兵种）。
    /// </para>
    /// Init 时把 value 累加进 Force.Bonus 的运行时增量，Clear 时原样扣回，
    /// 因此技巧被移除 / 场景重建时效果可逆，不会残留。
    /// </summary>
    public abstract class ForceChangeBonusBase : ForceActionBase
    {
        /// <summary>配置的变化量，正负均可（负值为削弱）</summary>
        protected int value;

        /// <summary>兵种 kind 列表；null 表示全兵种</summary>
        protected List<int> kinds;

        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);

            value = p.Value<int>("value");
            JArray kindsArray = p.Value<JArray>("kinds");
            if (kindsArray != null)
            {
                kinds = new List<int>(kindsArray.Count);
                for (int i = 0; i < kindsArray.Count; i++)
                    kinds.Add(kindsArray[i].ToObject<int>());
            }

            // 立即生效：Action 挂载到 force.actionList 的同一时刻就写入加成
            Apply(1);
        }

        public override void Clear()
        {
            // 撤销：与 Init 严格对称，保证 RemoveTechnique 重建列表后数值回到基线
            Apply(-1);
        }

        /// <summary>由派生类把 value * sign 写入对应的加成项</summary>
        protected abstract void Apply(int sign);

        /// <summary>派生类取兵种目标：未配置 kinds 时用 0 代表全兵种</summary>
        protected int[] TargetKinds
        {
            get
            {
                if (kinds != null && kinds.Count > 0) return kinds.ToArray();
                return new int[] { 0 };
            }
        }

        /// <summary>势力加成数据；Action 挂载在 Force 上，理论上不会为 null</summary>
        protected ForceBonusData Bonus
        {
            get { return Force != null ? Force.Bonus : null; }
        }
    }
}
