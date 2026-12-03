using Newtonsoft.Json.Linq;
using System.Collections.Generic;

namespace Sango.Core.Action
{
    /// <summary>
    /// 魅惑：让目标敌军立刻攻击**它自己身边的友军**（友军互殴）。
    ///
    /// <para>
    /// 【原版说明】原版没有"魅惑"特技 / 状态：UnitState_Bousou 只是枚举里的死项（s11_enum_scen.h:933），
    /// 全代码库无引用；最接近的交乱计略只施加 UnitState_Konran（混乱 = 跳过行动，
    /// s11_sys_anim_unit_strategy.cpp:915-916、s11_game.cpp:811-813），不会主动攻击友军。
    /// 本类是按需求自行设计的即时倒戈效果，不是原版既有条目的复刻。
    /// </para>
    ///
    /// <para>
    /// 【为什么不用 SetMission 等下回合】Berserk（buff id 6）在 OnTroopTurnStart 时改任务，
    /// 目标是"最近敌军"且要等到目标自己的回合才开始行动，不满足"立马攻击"。
    /// 这里直接调用目标普攻的 <see cref="SkillInstance.Action"/> 同步结算一次攻击，
    ///  sacrifices 掉演出时序换即时性，并配套两道护栏：
    /// ① <see cref="applying"/> 静态重入闸门，防止攻击触发的 OnCombatHit 再次进入本效果；
    /// ② 只在目标存活、且身边有"它自己势力"的部队时才出手。
    /// </para>
    ///
    /// <para>
    /// 【触发点】trigger：
    /// 0 = 我方命中敌军后释放（默认，订阅 OnCombatHit）
    /// 1 = 指定 buff 施加到目标后立刻释放（订阅 OnTroopBuffApplied）
    /// 2 = 我方回合开始时对范围内敌军释放（订阅 OnTroopTurnStart）
    /// </para>
    ///
    /// <para>
    /// 【JSON 参数】
    /// trigger         0/1/2，见上
    /// skillType       trigger=0 时的技能分类：0 普攻 / 1 战法 / 2 计策 / 3 任意
    /// probability     触发概率（万分比，10000 = 必定；0 视为必定）
    /// bound           trigger=2 的释放半径 / 寻找倒戈目标的半径（默认 1）
    /// buffId          >0 时先给目标施加该状态（如 6 暴走），0 = 不施加
    /// turns           buff 持续回合（默认 1）
    /// requireBuffed   trigger=2 时只作用于已带 buffId 的目标
    /// immediateAttack 是否立即攻击（默认 true）
    /// </para>
    /// </summary>
    public class TroopCharmEffect : TroopActionBase
    {
        /// <summary>重入闸门：立即攻击触发的 OnCombatHit / OnTroopBuffApplied 不再进入本效果</summary>
        static bool applying;

        /// <summary>触发点：0 命中 / 1 状态施加 / 2 回合开始</summary>
        int trigger;
        /// <summary>技能分类：0 普攻 / 1 战法 / 2 计策 / 3 任意</summary>
        int skillType = 3;
        /// <summary>触发概率（万分比）</summary>
        int probability = 10000;
        /// <summary>释放半径 / 寻找倒戈目标的半径</summary>
        int bound = 1;
        /// <summary>施加的状态 Id（0 = 不施加）</summary>
        int buffId;
        /// <summary>状态持续回合</summary>
        int turns = 1;
        /// <summary>回合开始时是否只作用于已带该状态的目标</summary>
        bool requireBuffed;
        /// <summary>是否立即攻击</summary>
        bool immediateAttack = true;

        /// <summary>当前正在被魅惑的目标（扫描上下文）</summary>
        Troop charmTarget;
        /// <summary>倒戈对象：目标自己势力里距离最近的友军</summary>
        Troop victim;
        /// <summary>范围扫描委托（Init 时创建一次，热路径复用）</summary>
        System.Action<Cell> scanAction;
        /// <summary>回合开始收集敌军的缓冲（复用，避免每回合 new List）</summary>
        readonly List<Troop> enemyBuffer = new List<Troop>(8);
        /// <summary>回合开始收集敌军的扫描委托（Init 时创建一次）</summary>
        System.Action<Cell> collectScanAction;
        /// <summary>回合开始扫描上下文：当前持技部队</summary>
        Troop collectOwner;

        /// <summary>
        /// 初始化参数并按 trigger 订阅对应事件。
        /// </summary>
        /// <param name="p">JSON 参数对象</param>
        /// <param name="sangoObjects">装配宿主（[0] 部队，[1] 武将，末尾 Feature）</param>
        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);

            trigger = p.Value<int>("trigger");
            if (trigger < 0 || trigger > 2)
            {
                Sango.Log.Error("[魅惑效果] trigger 非法（仅支持 0/1/2），已按命中触发处理");
                trigger = 0;
            }

            skillType = p.Value<int>("skillType");
            if (skillType < 0 || skillType > 3)
                skillType = 3;

            int prob = p.Value<int>("probability");
            probability = prob > 0 ? prob : 10000;

            int b = p.Value<int>("bound");
            bound = b > 0 ? b : 1;

            buffId = p.Value<int>("buffId");
            int t = p.Value<int>("turns");
            turns = t > 0 ? t : 1;
            requireBuffed = p.Value<bool>("requireBuffed");
            immediateAttack = p["immediateAttack"] == null || p.Value<bool>("immediateAttack");

            scanAction = OnScanCellForVictim;
            collectScanAction = OnScanCellForCollectEnemy;

            if (Troop == null && Force == null)
            {
                Sango.Log.Error("[魅惑效果] 装配宿主既不是部队也不是势力，特技不会生效");
                return;
            }

            switch (trigger)
            {
                case 0:
                    GameEvent.OnCombatHit += OnCombatHit;
                    break;
                case 1:
                    GameEvent.OnTroopBuffApplied += OnTroopBuffApplied;
                    break;
                default:
                    GameEvent.OnTroopTurnStart += OnTroopTurnStart;
                    break;
            }
        }

        /// <summary>
        /// 退订事件。
        /// </summary>
        public override void Clear()
        {
            GameEvent.OnCombatHit -= OnCombatHit;
            GameEvent.OnTroopBuffApplied -= OnTroopBuffApplied;
            GameEvent.OnTroopTurnStart -= OnTroopTurnStart;
        }

        /// <summary>
        /// 事件驱动效果，不需要外部主动触发。
        /// </summary>
        /// <param name="triggerParam">触发参数（未使用）</param>
        public override void Execute(Trigger triggerParam)
        {
        }

        /// <summary>
        /// 命中触发：我方命中敌军后，按概率对目标释放魅惑。
        /// </summary>
        /// <param name="ctx">战斗上下文</param>
        void OnCombatHit(CombatContext ctx)
        {
            if (applying || ctx == null || ctx.caster == null)
                return;

            // 宿主判定：装配在部队上时只认该部队；装配在势力上时认该势力任一部队的命中。
            // 旧写法直接比较 ctx.caster != Troop，Force 宿主（Troop 为空）会永远不触发。
            if (Troop != null)
            {
                if (ctx.caster != Troop)
                    return;
            }
            else if (Force != null)
            {
                if (ctx.caster.BelongForce != Force)
                    return;
            }
            else
            {
                return;
            }

            if (skillType == 0 && !ctx.isNormal) return;
            if (skillType == 1 && (ctx.isStrategy || ctx.isNormal)) return;
            if (skillType == 2 && !ctx.isStrategy) return;

            Troop target = ctx.targetTroop;
            if (target == null || !target.IsAlive || ctx.caster.IsSameForce(target))
                return;

            ApplyCharm(target);
        }

        /// <summary>
        /// 状态施加触发：指定状态落到目标身上后立刻释放魅惑。
        /// </summary>
        /// <param name="target">状态目标</param>
        /// <param name="appliedBuffId">状态 Id</param>
        /// <param name="source">施加来源</param>
        /// <param name="turnCount">持续回合</param>
        void OnTroopBuffApplied(Troop target, int appliedBuffId, SangoObject source, int turnCount)
        {
            if (applying || buffId <= 0 || appliedBuffId != buffId)
                return;
            // 来源必须可归一为部队才能确认是"本方施加"；source 为空时无法判定归属，
            // 直接放弃，避免其它势力施加同 Id 状态时被本特技误触发。
            Troop sourceTroop = source != null ? source.AsTroop() : null;
            if (sourceTroop == null)
                return;
            if (Troop != null && sourceTroop != Troop)
                return;
            if (Force != null && sourceTroop.BelongForce != Force)
                return;
            if (target == null || !target.IsAlive || target == Troop)
                return;

            ApplyCharm(target);
        }

        /// <summary>
        /// 回合开始触发：对范围内敌军（或已带指定状态的敌军）释放魅惑。
        /// </summary>
        /// <param name="troop">当前回合开始的部队</param>
        /// <param name="scenario">当前剧本</param>
        void OnTroopTurnStart(Troop troop, Scenario scenario)
        {
            if (applying || troop == null || !troop.IsAlive || troop.cell == null)
                return;

            if (Troop != null)
            {
                if (Troop != troop)
                    return;
            }
            else if (Force != null && troop.BelongForce != Force)
            {
                return;
            }

            // 复用实例缓冲与委托，避免每回合 Spiral 扫描时分配 List 与闭包。
            enemyBuffer.Clear();
            collectOwner = troop;
            troop.cell.Spiral(bound, collectScanAction);
            collectOwner = null;

            for (int i = 0; i < enemyBuffer.Count; i++)
                ApplyCharm(enemyBuffer[i]);
            enemyBuffer.Clear();
        }

        /// <summary>
        /// 回合开始扫描：收集符合条件（敌军、可选已带状态）的目标。
        /// </summary>
        /// <param name="cell">被扫描的格子</param>
        void OnScanCellForCollectEnemy(Cell cell)
        {
            if (cell == null || cell.troop == null || !cell.troop.IsAlive)
                return;
            if (collectOwner == null || cell.troop == collectOwner || collectOwner.IsSameForce(cell.troop))
                return;
            if (requireBuffed && !HasBuffId(cell.troop, buffId))
                return;
            enemyBuffer.Add(cell.troop);
        }

        /// <summary>
        /// 检查目标是否带有指定 Id 的状态。
        /// BuffManager._buffs 是公开列表，FindBuff 是私有方法，因此这里直接遍历。
        /// </summary>
        /// <param name="target">目标部队</param>
        /// <param name="id">状态 Id</param>
        /// <returns>存在返回 true</returns>
        static bool HasBuffId(Troop target, int id)
        {
            if (target == null || id <= 0 || target.buffManager == null)
                return false;

            List<BuffInstance> buffs = target.buffManager._buffs;
            if (buffs == null)
                return false;

            for (int i = 0; i < buffs.Count; i++)
            {
                BuffInstance buff = buffs[i];
                if (buff != null && buff.Buff != null && buff.Buff.Id == id)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 对单个目标释放魅惑：施加状态（可选）并立即攻击它自己身边的友军。
        /// </summary>
        /// <param name="target">被魅惑的敌军</param>
        void ApplyCharm(Troop target)
        {
            if (target == null || !target.IsAlive || !GameRandom.Chance(probability, 10000))
                return;

            applying = true;
            try
            {
                if (buffId > 0)
                    target.AddBuff(buffId, turns, Troop);

                if (!immediateAttack)
                    return;

                victim = null;
                charmTarget = target;
                if (target.cell != null)
                    target.cell.Spiral(bound, scanAction);
                charmTarget = null;

                if (victim == null || !victim.IsAlive || victim == target)
                    return;

                SkillInstance skill = target.NormalSkill;
                if (skill == null || victim.cell == null)
                    return;

                skill.BeginNewCast();
                Sango.Log.Info($"[魅惑][{target.Name}] 受 [{Troop?.Name ?? Force?.Name}] 影响，倒戈攻击 [{victim.Name}]");
                // 普攻默认只对敌军结算伤害；魅惑的倒戈必须临时放开"可打友军"，
                // 否则只会施加混乱 / 眩晕而伤害为 0。标记只作用于这一次 Action。
                skill.forceDamageTeam = true;
                try
                {
                    skill.Action(victim.cell, 100);
                }
                finally
                {
                    skill.forceDamageTeam = false;
                }
            }
            finally
            {
                victim = null;
                charmTarget = null;
                applying = false;
            }
        }

        /// <summary>
        /// 扫描目标身边的友军（与目标同势力），取最近的一支作为倒戈对象。
        /// Spiral 按距离由近到远回调，命中即停即为最近。
        /// </summary>
        /// <param name="cell">被扫描的格子</param>
        void OnScanCellForVictim(Cell cell)
        {
            if (victim != null || cell == null)
                return;
            Troop other = cell.troop;
            if (other == null || !other.IsAlive || other == charmTarget)
                return;
            if (charmTarget == null || !charmTarget.IsSameForce(other))
                return;
            if (charmTarget.IsEnemy(other))
                return;
            victim = other;
        }
    }
}
