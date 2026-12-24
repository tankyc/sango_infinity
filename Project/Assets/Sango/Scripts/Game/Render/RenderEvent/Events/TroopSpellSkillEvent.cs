using Sango.Core;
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
        private bool isAction = false;
        readonly SkillTimelineInstance performer = new();
        private float time = 0;

        public void Init(SkillInstance skill, Cell spellCell, int criticalFactor)
        {
            performer.Reset();
            this.troop = skill.master;
            this.skill = skill;
            this.spellCell = spellCell;
            this.targetTroop = spellCell.troop;
            this.targetBuilding = spellCell.building;
            this.criticalFactor = criticalFactor;
            this.isAction = false;
            this.isAssistAttack = false;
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
            if (IsVisible())
            {
                if (isAssistAttack)
                    GameEvent.OnTroopAssistAttack?.Invoke(troop, targetTroop);
                // The authored score owns the opening sound, caption and effects.
                if (skill.timeline?.workshop != null)
                {
                    troop.Render.ShowSkill(skill, false, false);
                    return;
                }
                if (!skill.IsStrategy()) Sango.Core.San11.San11Sound.DrumTower(troop);
                if (skill.IsStrategy())
                {
                    GameMedia.Instance.PlaySfx(85); // 591103, SE 57
                    GameMedia.Instance.PlayPersonSay(troop.Leader, skill.GerPersonSay());
                }
                else if (!skill.IsNormal())
                {
                    GameMedia.Instance.PlaySfx(69);
                    GameMedia.Instance.PlayPersonSay(troop.Leader, skill.GerPersonSay());
                }
                else
                {
                    if (!skill.IsRange() && spellCell.building != null)
                    {
                        GameMedia.Instance.PlayPersonSay(troop.Leader, GameRandom.Chance(50) ? 2684 : 2698);
                    }
                    else
                    {
                        GameMedia.Instance.PlayPersonSay(troop.Leader, skill.GerPersonSay());
                    }

                }

                troop.Render.SetSmokeShow(true);
            }
            if (!skill.IsNormal())
                troop.Render?.ShowSkill(skill, false, false);
        }

        public override void Exit(Scenario scenario)
        {
            CancelPlayback();
            if (isAction) GameEvent.OnSkillActionEnd?.Invoke(skill, spellCell, targetTroop, targetBuilding);
        }

        // A scenario can be unloaded before the scripted attack reaches its hit frame.
        internal void CancelPlayback()
        {
            performer.Reset();
            if (troop != null && troop.Render != null && IsVisible())
            {
                troop.Render.SetSmokeShow(false);
            }
        }

        public override bool IsVisible()
        {
            return troop?.Render?.IsVisible() == true;
        }

        public override bool Update(Scenario scenario, float deltaTime)
        {
            // 放在最前面: 目标已消失时不能再走下面的分支, 否则会当场 Action() 把伤害打到空格里
            if (!isAction && IsAssistCancelled())
            {
                Troop.LogAssist($"[{(troop == null ? "null" : troop.Name)}] 的援助取消: 目标[{(targetTroop == null ? "null" : targetTroop.Name)}]已不在场, 不播动画也不出手");
                IsDone = true;
                return IsDone;
            }
            if (Input.GetMouseButtonDown(0) || (!IsVisible() && !(isAction && !troop.IsAlive && performer.Playback?.HasTail == true)))
            {
                performer.Skip(Action);
                troop?.Render?.SetAniShow(0);
                IsDone = true;
                return IsDone;
            }
            IsDone = performer.Play(skill, spellCell, time, Action, false);
            time += deltaTime;
            return IsDone;
        }


        public void Action()
        {
            if (isAction) return;
            isAction = true;
            skill.ResolveAction(spellCell, criticalFactor, performer.Playback);
        }

    }
}
