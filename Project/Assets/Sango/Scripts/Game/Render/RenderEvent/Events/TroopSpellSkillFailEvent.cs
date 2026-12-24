using Sango.Core;
using UnityEngine;


namespace Sango.Render
{
    public class TroopSpellSkillFailEvent : RenderEventBase
    {
        public Troop troop;
        public SkillInstance skill;
        public Troop targetTroop;
        public BuildingBase targetBuilding;
        public Cell spellCell;
        private bool isAction = false;
        TroopCast playback;
        private SkillInstance replaceSkill;
        private bool blocked;
        private float time = 0;

        public void Init(Troop troop, SkillInstance skill, Cell spellCell)
        {
            this.troop = troop;
            this.skill = skill;
            this.spellCell = spellCell;
            this.targetTroop = spellCell.troop;
            this.targetBuilding = spellCell.building;
            this.isAction = false;
            this.replaceSkill = null;
            blocked = skill.StrategyBlocked;
            this.time = 0;
            IsDone = false;
        }
        public override void Enter(Scenario scenario)
        {
            isAction = false;
            time = 0;
            if (IsVisible())
            {
                // A failed strategy still has its casting cue. SE 95 requires an actual block.
                GameMedia.Instance.PlaySfx(skill.IsStrategy() ? 85 : 74);
                troop.Render.SetSmokeShow(true);
            }

            if (!skill.IsStrategy())
            {
                replaceSkill = skill.IsRange() ? troop.NormalRangeSkill : troop.NormalSkill;
            }

            if (!skill.IsNormal())
                troop.Render.ShowSkill(skill, true, false);
        }

        public override void Exit(Scenario scenario)
        {
            replaceSkill?.EndPerformance();
            playback?.Finish();
            playback = null;
            if (IsVisible())
            {
                troop.Render.SetSmokeShow(false);
            }
            if (replaceSkill == null)
                GameEvent.OnSkillActionEnd?.Invoke(skill, spellCell, targetTroop, targetBuilding);

            // 战法落空的替代普攻和反击都可能击溃部队。快进与正常播放只在这里汇合一次。
            if (isAction && troop.IsAlive && targetTroop?.IsAlive == true && spellCell.troop == targetTroop)
                GameEvent.OnTroopSkillFailed?.Invoke(troop, targetTroop, skill.IsStrategy());
        }

        public override bool IsVisible()
        {
            return troop.Render.IsVisible();
        }

        /// <summary>
        /// 扣除本次施法失败的气力消耗。
        /// 与成功路径(SkillInstance.Action 末尾统一扣气力)保持一致:
        /// 只要施法动作已经发生, 无论玩家是否跳过动画、部队是否在屏幕内,
        /// 只要施法部队还存活, 就要扣掉该技能自身的 costEnergy。
        /// 注意: 只扣失败技能本身的消耗, 不扣 replaceSkill(普攻)的消耗。
        /// </summary>
        void DeductCostEnergy()
        {
            if (skill != null && troop != null && troop.IsAlive)
                troop.ChangeMorale(-skill.GetCostEnergy(troop), false);
        }

        public override bool Update(Scenario scenario, float deltaTime)
        {
            if (!IsVisible() || Input.GetMouseButtonDown(0))
            {
                Action();
                troop?.Render?.SetAniShow(0);
                // 修复: 跳过动画(部队不在屏幕内/玩家点击快进)时此前不扣气力,
                // 导致技能失败可以"免费"白嫖一次出手, 这里补上统一扣气力
                DeductCostEnergy();
                IsDone = true;
                return IsDone;
            }

            if (replaceSkill == null)
            {
                if (blocked && (targetTroop?.GetRender() ?? targetBuilding?.GetRender())?.IsEffectVisible() == true)
                    Sango.Core.San11.San11Sound.Play(95); // 59357A
                Action();
                IsDone = true;
                // 修复: 此前只对计略类技能扣气力, 其它有消耗的技能失败时不扣;
                // 现统一扣除失败技能自身的气力消耗
                DeductCostEnergy();

                troop?.Render?.SetAniShow(0);
                return IsDone;
            }

            IsDone = replaceSkill.UpdateRender(spellCell, scenario, time, Action, ref playback, false);
            time += deltaTime;
            if (IsDone)
            {
                // 修复: 非计略技能失败时, 此前只通过 replaceSkill.Action 扣了普攻的气力(通常为0),
                // 失败技能本身的气力从未扣除, 这里在替代演出结束时补扣
                DeductCostEnergy();
            }
            return IsDone;
        }


        public void Action()
        {
            if (isAction) return;

            if (replaceSkill != null)
            {
                // 【原版对齐】战法命中率失败：伤害由普攻照打，但功绩 / 能力经验 / 适性经验取该战法的
                // **未命中行**（s11_sys_anim_unit.cpp:1090
                //   `get_exp(tactic->get_exp() + 1 - tactic_hit - critical)`，tactic_hit=0 ⇒ 组首+2）。
                // 例：突刺失败仍给 10 功绩、武力 +1、枪 +1，而普攻行是 20 功绩。
                replaceSkill.forcedExpEvent = (int)skill.GetCombatExpEvent(false, false);
                // 【一次出手 = 一个序号】替打用的普攻实例是部队共享的，castSerial 还留着上一发普攻的号，
                // 不换号会让"一次出手只结算一次"的 Action 把这一发误判成"已结算"而跳过。
                replaceSkill.BeginNewCast();
                try
                {
                    replaceSkill.Action(spellCell, 100);
                }
                finally
                {
                    // 普攻实例是部队共享的，必须在同一次调用内复位，否则后续普攻会全部套用 miss 行。
                    replaceSkill.forcedExpEvent = -1;
                }
            }
            else if (skill != null && skill.IsStrategy() && troop != null && troop.IsAlive)
            {
                // 计略失败没有普攻替代（replaceSkill 为 null），但原版 add_strategy_exp 依然按 miss 行结算：
                // s11_sys_anim_unit_strategy.cpp:1326 `get_exp(Exp_KakeiMiss + 3 * strategy_id - hit - critical)`，
                // hit=0 ⇒ miss 行（功绩 10~20、智力 +1、技巧点 0）。
                troop.GainEP(skill.GetCombatExpEvent(false, false));
            }

            isAction = true;
        }

    }
}
