using Sango.Core;
using Sango.Core.San11;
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
        private bool exited;
        private bool actionStarted;
        readonly SkillTimelineInstance performer = new();
        System.Action resolve;
        System.Action Resolver => resolve ??= Action;
        SchemePlayback scheme;
        private SkillInstance replaceSkill;
        private bool blocked;
        private float time = 0;

        public void Init(Troop troop, SkillInstance skill, Cell spellCell)
        {
            scheme?.Dispose();
            scheme = null;
            performer.Reset();
            this.troop = troop;
            this.skill = skill;
            this.spellCell = spellCell;
            this.targetTroop = spellCell.troop;
            this.targetBuilding = spellCell.building;
            this.isAction = false;
            exited = false;
            actionStarted = false;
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
                scheme = SchemePlayback.Begin(skill, spellCell, blocked ? SchemeResult.Detected : SchemeResult.Failed, false);
                if (scheme != null) return;
                // A failed strategy still has its casting cue. SE 95 requires an actual block.
                GameMedia.Instance.PlaySfx(skill.IsStrategy() ? 85 : 74);
                troop.Render.SetSmokeShow(true);
            }

            if (!skill.IsStrategy())
            {
                replaceSkill = skill.IsRange() ? troop.NormalRangeSkill : troop.NormalSkill;
                // 命中帧才会开始新的结算，普攻演出在此之前已经读取援助标记。
                if (replaceSkill != null) replaceSkill.assistAttackFlag = false;
            }

            if (!skill.IsNormal())
                troop.Render?.ShowSkill(skill, true, false);
        }

        public override void Exit(Scenario scenario)
        {
            if (exited) return;
            exited = true; // 清理和完成回调均可能重入。
            scheme?.Dispose();
            scheme = null;
            performer.Reset();
            troop?.Render?.SetSmokeShow(false);
            if (isAction && replaceSkill == null)
                GameEvent.OnSkillActionEnd?.Invoke(skill, spellCell, targetTroop, targetBuilding);

            // 战法落空的替代普攻和反击都可能击溃部队。快进与正常播放只在这里汇合一次。
            if (isAction && troop.IsAlive && targetTroop?.IsAlive == true && spellCell.troop == targetTroop)
                GameEvent.OnTroopSkillFailed?.Invoke(troop, targetTroop, skill.IsStrategy());
        }

        public override bool IsVisible()
        {
            return troop?.Render?.IsEffectVisible() == true;
        }

        public override bool Update(Scenario scenario, float deltaTime)
        {
            if (IsDone) return true;
            if ((scheme?.ShowingFlat != true && Input.GetMouseButtonDown(0)) ||
                (!IsVisible() && !(isAction && !troop.IsAlive && performer.Playback?.HasTail == true)))
            {
                scheme?.Dispose();
                performer.Skip(Resolver);
                troop?.Render?.SetAniShow(0);
                IsDone = true;
                return true;
            }
            if (scheme != null)
            {
                IsDone = scheme.Play(time, Resolver);
                time += deltaTime;
                return IsDone;
            }
            if (replaceSkill == null)
            {
                if (blocked && (targetTroop?.GetRender() ?? targetBuilding?.GetRender())?.IsEffectVisible() == true)
                    Sango.Core.San11.San11Sound.Play(95);
                Action();
                IsDone = true;
                troop?.Render?.SetAniShow(0);
                return true;
            }
            IsDone = performer.Play(replaceSkill, spellCell, time, Resolver, false);
            time += deltaTime;
            return IsDone;
        }

        public void Action()
        {
            if (exited || actionStarted) return;
            actionStarted = true; // 防重入。结算成功返回后才允许 Exit 发送完成事件。
            // 跳过、正常演出及替代普攻共用一次扣费。若普攻破城，扣费也早于入城合兵。
            skill?.PayCastCost(troop);

            if (replaceSkill != null)
            {
                // 战法命中率失败：伤害由普攻照打，但功绩 / 能力经验 / 适性经验取该战法的
                // **未命中行**（`get_exp(tactic->get_exp() + 1 - tactic_hit - critical)`，tactic_hit=0 ⇒ 组首+2）。
                // 例：突刺失败仍给 10 功绩、武力 +1、枪 +1，而普攻行是 20 功绩。
                replaceSkill.forcedExpEvent = (int)skill.GetCombatExpEvent(false, false);
                // 【一次出手 = 一个序号】替打用的普攻实例是部队共享的，castSerial 还留着上一发普攻的号，
                // 不换号会让"一次出手只结算一次"的 Action 把这一发误判成"已结算"而跳过。
                replaceSkill.ResetStrategyTechniquePointFlag();
                replaceSkill.tempCriticalFactor = 100;
                replaceSkill.BeginNewCast();
                try
                {
                    replaceSkill.ResolveAction(spellCell, 100, performer.Playback);
                }
                finally
                {
                    // 普攻实例是部队共享的，必须在同一次调用内复位，否则后续普攻会全部套用 miss 行。
                    replaceSkill.forcedExpEvent = -1;
                }
            }
            else if (skill != null && skill.IsStrategy() && troop != null && troop.IsAlive)
            {
                // hit=0 ⇒ miss 行（功绩 10~20、智力 +1、技巧点 0）。
                troop.GainEP(skill.GetCombatExpEvent(false, false));
            }
            isAction = true;
        }

    }
}
