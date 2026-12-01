using Newtonsoft.Json.Linq;
using System.Collections.Generic;

namespace Sango.Core.Action
{
    /// <summary>
    /// 回合开始落雷：持技部队在自己的回合开始时，对范围内敌军逐格降下落雷并造成固定伤害。
    ///
    /// <para>
    /// 【原版出处与差异】原版落雷是主动计略 StrategyId_Rakurai（s11_enum_preset.h:2455），
    /// 由鬼门 SkillId_Kimon 解锁后可主动选择施放（s11_sys_unit_target.cpp:344-348），
    /// 命中目标并波及周围 1 格（s11_sys_anim_unit_strategy.cpp:1228-1233），
    /// 伤害固定 1500 + rand_int(1000)（s11_sys_damage.cpp:1045-1049）。
    /// 原版没有"回合开始自动落雷"的特技实现，本类是按需求把同一伤害口径挂到回合开始钩子，
    /// 属于本项目自行设计，不是原版既有条目。
    /// </para>
    ///
    /// <para>
    /// 【伤害口径】沿用 SkillInstance 的落雷伤害：每目标独立随机 1500~2500，
    /// 不受攻防 / 兵力公式影响，与 SkillInstance.cs:1304-1309 的 ThunderSkillId 分支完全同口径。
    /// 用 BeginSuppressDamageModifier/EndSuppressDamageModifier 包住，避免本方增伤 / 敌方减伤特技
    /// 把"固定伤害"二次修正（与 TroopTurnDrainTroops 同一口径）。
    /// </para>
    ///
    /// <para>
    /// 【JSON 参数】
    /// bound        作用半径（格），0 按 1 处理（原版落雷波及 1 格）
    /// probability  每个目标独立命中概率（万分比，10000 = 必定；0 视为必定）
    /// damageMin    伤害下限（默认 1500）
    /// damageMax    伤害上限（默认 2500）
    /// targetType   作用对象：2 敌军（默认）/ 1 友军 / 3 范围内所有（不含自身）
    /// requireIntelligence  是否按智力判定命中（默认 false）；true 时每个目标按
    ///             原版落雷成功率公式 A智*0.6+15+C（C：目标异常状态 +10）独立判定
    /// </para>
    /// </summary>
    public class TroopTurnThunderbolt : TroopActionBase
    {
        /// <summary>作用半径（格）</summary>
        int bound = 1;
        /// <summary>每个目标的命中概率（万分比）</summary>
        int probability = 10000;
        /// <summary>伤害下限</summary>
        int damageMin = 1500;
        /// <summary>伤害上限</summary>
        int damageMax = 2500;
        /// <summary>作用对象：0 自身 / 1 友军 / 2 敌军 / 3 所有</summary>
        int targetType = 2;
        /// <summary>是否使用原版智力成功率公式</summary>
        bool requireIntelligence;

        /// <summary>范围内目标复用缓冲（避免每回合 new List）</summary>
        readonly List<Troop> targetBuffer = new List<Troop>(8);
        /// <summary>范围扫描委托（Init 时创建一次，热路径复用）</summary>
        System.Action<Cell> collectScanAction;
        /// <summary>扫描上下文：当前持技部队</summary>
        Troop scanOwner;

        /// <summary>
        /// 初始化参数并订阅回合开始事件。
        /// </summary>
        /// <param name="p">JSON 参数对象</param>
        /// <param name="sangoObjects">装配宿主（[0] 部队，[1] 武将，末尾 Feature）</param>
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);

            int b = p.Value<int>("bound");
            bound = b > 0 ? b : 1;

            int prob = p.Value<int>("probability");
            probability = prob > 0 ? prob : 10000;

            int min = p.Value<int>("damageMin");
            damageMin = min > 0 ? min : 1500;
            int max = p.Value<int>("damageMax");
            damageMax = max > 0 ? max : 2500;
            if (damageMax < damageMin)
                damageMax = damageMin;

            targetType = p.Value<int>("targetType");
            if (targetType == 0)
                targetType = 2;
            requireIntelligence = p.Value<bool>("requireIntelligence");

            collectScanAction = OnScanCellForCollect;

            if (Troop == null && Force == null)
            {
                Sango.Log.Error("回合开始落雷效果的装配宿主既不是部队也不是势力，特技不会生效");
                return;
            }

            GameEvent.OnTroopTurnStart += OnTroopTurnStart;
        }

        /// <summary>
        /// 退订事件。
        /// </summary>
        public override void Clear()
        {
            GameEvent.OnTroopTurnStart -= OnTroopTurnStart;
        }

        /// <summary>
        /// 事件驱动效果，不需要外部主动触发。
        /// </summary>
        /// <param name="trigger">触发参数（未使用）</param>
        public override void Execute(Trigger trigger)
        {
        }

        /// <summary>
        /// 部队回合开始：只处理持技部队自己（或势力内部队）的那一次回调，然后结算落雷。
        /// </summary>
        /// <param name="troop">当前回合开始的部队</param>
        /// <param name="scenario">当前剧本</param>
        void OnTroopTurnStart(Troop troop, Scenario scenario)
        {
            if (troop == null || !troop.IsAlive || troop.cell == null)
                return;

            // 只处理持技部队自己的回合开始；装配在势力上时对该势力每支部队结算一次。
            if (Troop != null)
            {
                if (Troop != troop)
                    return;
            }
            else if (Force != null && troop.BelongForce != Force)
            {
                return;
            }

            CollectTargets(troop);

            BeginSuppressDamageModifier();
            try
            {
                for (int i = 0; i < targetBuffer.Count; i++)
                {
                    Troop target = targetBuffer[i];
                    if (target == null || !target.IsAlive)
                        continue;

                    if (!GameRandom.Chance(probability, 10000))
                        continue;

                    if (requireIntelligence && !ThunderHits(troop, target))
                        continue;

                    int damage = GameRandom.Range(damageMin, damageMax + 1);
                    if (damage <= 0)
                        continue;
                    if (damage > target.troops)
                        damage = target.troops;

                    Sango.Log.Info($"[回合落雷][{troop.Name}] 对 [{target.Name}] 造成 {damage} 兵力伤害");
                    target.ChangeTroops(-damage, troop, 0);
                }
            }
            finally
            {
                EndSuppressDamageModifier();
            }
        }

        /// <summary>
        /// 原版落雷成功率：A智*0.6+15+C（C：目标异常状态 +10），上限 99%、下限 15%。
        /// 出处：s11_sys_unit_target.cpp 的落雷可选判定、SkillSuccessMethod.ThunderboltSuccessMethod。
        /// </summary>
        /// <param name="caster">施法部队</param>
        /// <param name="target">目标部队</param>
        /// <returns>命中返回 true</returns>
        static bool ThunderHits(Troop caster, Troop target)
        {
            int c = target.HasControlBuff() ? 10 : 0;
            int rate = (int)(caster.Intelligence * 0.6f) + 15 + c;
            if (rate > 99)
                rate = 99;
            if (rate < 15)
                rate = 15;
            return GameRandom.Chance(rate);
        }

        /// <summary>
        /// 按半径与敌我关系收集目标部队。
        /// </summary>
        /// <param name="owner">持技部队</param>
        void CollectTargets(Troop owner)
        {
            targetBuffer.Clear();
            if (owner.cell == null)
                return;

            scanOwner = owner;
            owner.cell.Spiral(bound, collectScanAction);
            scanOwner = null;
        }

        /// <summary>
        /// 目标收集扫描：格上有存活部队且符合敌我关系时加入缓冲。
        /// </summary>
        /// <param name="cell">被扫描的格子</param>
        void OnScanCellForCollect(Cell cell)
        {
            if (cell == null)
                return;

            Troop other = cell.troop;
            if (other == null || !other.IsAlive || other == scanOwner)
                return;

            switch (targetType)
            {
                case 1:
                    if (!scanOwner.IsSameForce(other))
                        return;
                    break;
                case 2:
                    if (!scanOwner.IsEnemy(other))
                        return;
                    break;
                default:
                    break;
            }

            // Spiral 每格只回调一次，且一格最多一支部队，无需去重
            targetBuffer.Add(other);
        }
    }
}
