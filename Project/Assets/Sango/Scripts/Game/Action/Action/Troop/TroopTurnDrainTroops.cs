using Newtonsoft.Json.Linq;
using System.Collections.Generic;

namespace Sango.Core.Action
{
    /// <summary>
    /// 回合开始时对范围内部队转移兵力（攻心 / 轮回一类效果的通用实现）。
    ///
    /// <para>
    /// 【两种模式】
    /// · mode = 0 抽取（攻心）：把半径内敌军的兵力按配置比例转给自己；
    /// · mode = 1 恢复（轮回）：给半径内友军补充兵力，数量与主将魅力相关。
    /// </para>
    /// <para>
    /// 【为什么与魅力挂钩】设计稿写明"数值和魅力相关""与君主和主将的魅力有关系"，
    /// 因此基数取 <c>主将魅力 × percent%</c>，再由 <c>divByTargetCount</c> 决定
    /// "目标越多、单体越少"（对应"范围内部队数量越多，单回合恢复兵力数量越少"）。
    /// </para>
    /// <para>
    /// 【为什么抑制伤害修正】这里改兵力是"效果结算"而不是"战斗伤害"，
    /// 若不抑制，敌方的减伤特技会把吸取量打折、我方的增伤特技反而会放大吸取量。
    /// 用 <c>BeginSuppressDamageModifier</c> 包住整个结算区间，与陷阱结算同一口径。
    /// </para>
    /// </summary>
    public class TroopTurnDrainTroops : TroopTroopActionBase
    {
        /// <summary>作用半径（格），配置 0 时按 1 处理</summary>
        int bound;

        /// <summary>0 抽取敌军 / 1 恢复友军</summary>
        int mode;

        /// <summary>按基数的百分比折算抽取量（基数由 baseSource 决定）</summary>
        int percent;

        /// <summary>
        /// 抽取基数来源：0 = 主将魅力 × percent%（旧口径，兼容既有配置）；
        /// 1 = 目标当前兵力 × percent%（"回合开始扣百分比敌军兵力，加给自己"）。
        /// </summary>
        int baseSource;

        /// <summary>单回合单个目标的兵力上限（0 表示不限制）</summary>
        int maxPerTurn;

        /// <summary>1 = 目标越多单体越少（默认）/ 0 = 每个目标都用全额</summary>
        int divByTargetCount;

        /// <summary>目标复用表（避免每次回合都新分配 List）</summary>
        readonly List<Troop> targetBuffer = new List<Troop>(16);

        /// <summary>目标收集扫描委托（Init 时创建一次，避免每回合分配闭包）</summary>
        System.Action<Cell> collectScanAction;

        /// <summary>
        /// 初始化。
        /// <para>
        /// JSON 参数：bound、mode、percent（缺省回落到 value）、maxPerTurn、
        /// divByTargetCount（缺省 1）。
        /// </para>
        /// </summary>
        /// <param name="p">JSON 参数对象</param>
        /// <param name="sangoObjects">相关游戏对象</param>
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);

            if (Troop == null)
            {
                Sango.Log.Error("TroopTurnDrainTroops 只能配在部队（特技）上，配在势力上不会生效");
                return;
            }

            bound = p.Value<int>("bound");
            if (bound <= 0)
                bound = 1;

            mode = p.Value<int>("mode");
            percent = p.Value<int?>("percent") ?? value;
            baseSource = p.Value<int>("baseSource");
            maxPerTurn = p.Value<int>("maxPerTurn");
            divByTargetCount = p.Value<int?>("divByTargetCount") ?? 1;

            collectScanAction = OnScanCellForCollect;

            GameEvent.OnTroopTurnStart += OnTroopTurnStart;
        }

        /// <summary>退订事件（Action 被清理时必须调用）</summary>
        public override void Clear()
        {
            GameEvent.OnTroopTurnStart -= OnTroopTurnStart;
        }

        /// <summary>
        /// 目标收集扫描：按 mode 决定收友军还是敌军，排除自身。
        /// </summary>
        /// <param name="cell">被扫描的格子</param>
        void OnScanCellForCollect(Cell cell)
        {
            Troop t = cell != null ? cell.troop : null;
            if (t == null || t == Troop)
                return;

            bool same = t.IsSameForce(Troop);
            if (mode == 0 ? same : !same)
                return;

            targetBuffer.Add(t);
        }

        /// <summary>
        /// 回合开始时结算一次兵力转移。
        /// </summary>
        /// <param name="troop">本回合开始的部队</param>
        /// <param name="scenario">场景对象</param>
        void OnTroopTurnStart(Troop troop, Scenario scenario)
        {
            // 只在拥有者自己的回合触发：每支部队回合开始都会派发，不做此判断会结算 N 次
            if (Troop == null || troop != Troop)
                return;
            if (troop.cell == null)
                return;

            // 旧口径（baseSource=0）直接以主将魅力为基数；新口径（baseSource=1）
            // 的基数取每个目标自身的当前兵力，不能在收集目标前用主将属性预判。
            int baseAmount = baseSource == 0 ? troop.Glamour * percent / 100 : 0;
            if (baseSource == 0 && baseAmount <= 0)
                return;

            targetBuffer.Clear();
            troop.cell.Spiral(bound, collectScanAction);

            if (targetBuffer.Count == 0)
                return;

            int amount = divByTargetCount == 1 ? baseAmount / targetBuffer.Count : baseAmount;
            if (amount < 1)
                amount = 1;
            if (maxPerTurn > 0 && amount > maxPerTurn)
                amount = maxPerTurn;

            BeginSuppressDamageModifier();
            try
            {
                for (int i = 0; i < targetBuffer.Count; i++)
                {
                    Troop t = targetBuffer[i];
                    if (t == null || !t.IsAlive)
                        continue;

                    // 新口径：每个目标按自身当前兵力折算，再夹到"最多抽光"，
                    // 防止 ChangeTroops 把目标扣成负数兵力。
                    int change = amount;
                    if (baseSource == 1)
                    {
                        change = t.troops * percent / 100;
                        if (mode == 0 && change > t.troops)
                            change = t.troops;
                        if (change < 1)
                            continue;
                        if (maxPerTurn > 0 && change > maxPerTurn)
                            change = maxPerTurn;
                    }

                    if (mode == 0)
                    {
                        // 抽取：敌军减、自己加，形成"吸血"而非凭空增兵
                        t.ChangeTroops(-change, troop, 0);
                        troop.ChangeTroops(change, troop, 0);
                    }
                    else
                    {
                        t.ChangeTroops(change, troop, 0);
                    }
                }
            }
            finally
            {
                EndSuppressDamageModifier();
            }
        }
    }
}
