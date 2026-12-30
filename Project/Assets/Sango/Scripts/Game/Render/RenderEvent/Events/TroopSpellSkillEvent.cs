using Sango.Core;
using Sango.Core.San11;
using UnityEngine;

namespace Sango.Render
{
    public class TroopSpellSkillEvent : RenderEventBase
    {
        public Troop troop;
        public Troop targetTroop;
        public BuildingBase targetBuilding;
        public SkillInstance skill;
        public Cell spellCell;
        public int criticalFactor;
        /// <summary>
        /// 这场施法是不是"援助补刀", 由 Troop.DoAssistAttack 排入队列后标上。
        /// 援助是排队演出的, 轮到它时前面几发补刀可能已经把敌军打灭,
        /// 那时整场取消(不播表现也不出手), 否则就是对着空格子放空炮
        /// </summary>
        public bool isAssistAttack;
        // 连击可能复用原技能，还射则创建新实例。来源跟随这一条事件，避免影响下一次主动出手。
        internal bool secondaryAttack;
        private bool isAction = false;
        private bool exited;
        private bool actionStarted;
        readonly SkillTimelineInstance performer = new();
        System.Action resolve;
        System.Action Resolver => resolve ??= Action;
        SchemePlayback scheme;
        bool opening, fading;
        internal bool Critical => criticalFactor > 100 && !skill.IsNormal();
        internal bool HasCutIn => Critical && !skill.IsStrategy() && troop.IsPlayer && skill.timeline?.workshop == null;
        private float time = 0;

        public void Init(SkillInstance skill, Cell spellCell, int criticalFactor)
        {
            CancelPlayback();
            this.troop = skill.master;
            this.skill = skill;
            this.spellCell = spellCell;
            this.targetTroop = spellCell.troop;
            this.targetBuilding = spellCell.building;
            this.criticalFactor = criticalFactor;
            this.isAction = false;
            exited = false;
            actionStarted = false;
            this.isAssistAttack = false;
            secondaryAttack = false;
            this.time = 0;
            IsDone = false;
        }

        /// <summary>
        /// 援助是否已经失去意义: 援助方或敌军已不在场, 或敌军已不在当初那个格子上
        /// </summary>
        bool IsAssistCancelled()
        {
            if (!isAssistAttack) return false;
            if (troop == null || !troop.IsAlive) return true;
            if (targetTroop == null || !targetTroop.IsAlive) return true;
            // 敌军被消灭后该格换了别支部队, 也不能再拿它当援助目标
            return spellCell.troop != targetTroop;
        }

        public override void Enter(Scenario scenario)
        {
            isAction = false;
            time = 0;
            // 已经没意义的援助连呼喝、烟尘都不该演, Update 里会直接把这帧收尾
            if (IsAssistCancelled()) return;
            // 援护排队时普攻可能被其他动作复用，播放和命中时按这次事件恢复标记。
            if (isAssistAttack) skill.assistAttackFlag = true;
            if (!IsVisible()) return;
            if (isAssistAttack)
                GameEvent.OnTroopAssistAttack?.Invoke(troop, targetTroop);
            if (skill.timeline?.workshop != null)
            {
                troop.Render.ShowSkill(skill, false, Critical);
                return;
            }
            scheme = SchemePlayback.Begin(skill, spellCell, SchemeResult.Success, Critical);
            if (scheme != null) return;
            if (!skill.IsStrategy()) San11Sound.DrumTower(troop);
            if (HasCutIn)
            {
                // 584E80: voice 33, SE 114/25 and portrait precede 564CB0.
                San11Sound.TacticCritical(troop.Leader);
                opening = true;
                TroopSkillCutIn.Show(troop, 0, TroopSkillCutIn.TacticSeconds);
            }
            else BeginAttack();
        }

        internal static int TacticAction(int skillId) => skillId switch
        {
            >= 3 and <= 18 => skillId + 3,
            >= 19 and <= 21 => skillId + 7,
            _ => -1
        };

        void BeginAttack()
        {
            if (skill.IsStrategy())
            {
                // Modded strategies with their own visualizer keep the legacy path.
                GameMedia.Instance.PlaySfx(Critical ? 91 : 85);
                GameMedia.Instance.PlayPersonSay(troop.Leader, skill.GerPersonSay());
            }
            else if (!skill.IsNormal())
            {
                int action = TacticAction(skill.Id);
                if (action >= 0 && skill.timeline == null)
                    San11Sound.TacticVoice(troop.Leader, action);
                else
                    GameMedia.Instance.PlayPersonSay(troop.Leader, skill.GerPersonSay());
                GameMedia.Instance.PlaySfx(Critical ? 75 : 69); // SE 78 / 49
            }
            else if (!skill.IsRange() && spellCell.building != null)
                GameMedia.Instance.PlayPersonSay(troop.Leader, San11Sound.VoiceChoice(2684, 2698));
            else
                GameMedia.Instance.PlayPersonSay(troop.Leader, skill.GerPersonSay());
            troop.Render.SetSmokeShow(true);
            if (!skill.IsNormal()) troop.Render.ShowSkill(skill, false, Critical);
        }

        public override void Exit(Scenario scenario)
        {
            if (exited) return;
            exited = true; // 清理和完成回调均可能重入。
            CancelPlayback();
            if (isAction) GameEvent.OnSkillActionEnd?.Invoke(skill, spellCell, targetTroop, targetBuilding);
        }

        // 援助落空时不会进入 ResolveAction。延迟收尾的旧事件不能清掉后续援助。
        void ReleaseCancelledAssist()
        {
            if (isAssistAttack && !actionStarted && skill != null &&
                (troop?.skillRenderEvent == null || ReferenceEquals(troop.skillRenderEvent, this)))
                skill.assistAttackFlag = false;
        }

        // A scenario can be unloaded before the scripted attack reaches its hit frame.
        internal void CancelPlayback()
        {
            ReleaseCancelledAssist();
            if (opening || fading) TroopSkillCutIn.Close();
            opening = fading = false;
            scheme?.Dispose();
            scheme = null;
            performer.Reset();
            troop?.Render?.SetSmokeShow(false);
        }

        public override bool IsVisible()
        {
            return troop?.Render?.IsEffectVisible() == true;
        }

        public override bool Update(Scenario scenario, float deltaTime)
        {
            if (IsDone) return true;
            // 放在最前面: 目标已消失时不能再走下面的分支, 否则会当场 Action() 把伤害打到空格里
            if (!isAction && IsAssistCancelled())
            {
                ReleaseCancelledAssist();
                Troop.LogAssist($"[{(troop == null ? "null" : troop.Name)}] 的援助取消: 目标[{(targetTroop == null ? "null" : targetTroop.Name)}]已不在场, 不播动画也不出手");
                IsDone = true;
                return IsDone;
            }
            if ((!opening && scheme?.ShowingFlat != true && Input.GetMouseButtonDown(0)) ||
                (!IsVisible() && !(isAction && !troop.IsAlive && performer.Playback?.HasTail == true)))
            {
                scheme?.Dispose();
                performer.Skip(Resolver);
                troop?.Render?.SetAniShow(0);
                IsDone = true;
                return IsDone;
            }
            if (opening)
            {
                TroopSkillCutIn.Sample(time);
                if (time < TroopSkillCutIn.TacticSeconds)
                {
                    time += deltaTime;
                    return false;
                }
                opening = false;
                fading = TroopSkillCutIn.IsOpen;
                time -= TroopSkillCutIn.TacticSeconds;
                BeginAttack();
            }
            else if (fading)
            {
                TroopSkillCutIn.Sample(time + TroopSkillCutIn.TacticSeconds);
                fading = TroopSkillCutIn.IsOpen;
            }
            IsDone = scheme != null ? scheme.Play(time, Resolver) :
                performer.Play(skill, spellCell, time, Resolver, Critical);
            time += deltaTime;
            return IsDone;
        }


        public void Action()
        {
            if (exited || actionStarted) return;
            actionStarted = true; // 防重入。结算成功返回后才允许 Exit 发送完成事件。
            if (isAssistAttack) skill.assistAttackFlag = true;
            skill.ResolveAction(spellCell, criticalFactor, performer.Playback, secondaryAttack || isAssistAttack);
            isAction = true;
        }

    }
}
