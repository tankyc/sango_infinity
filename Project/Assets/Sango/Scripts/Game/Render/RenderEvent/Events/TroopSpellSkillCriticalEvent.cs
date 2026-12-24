using Sango.Core;
using UnityEngine;

namespace Sango.Render
{
    public class TroopSpellSkillCriticalEvent : RenderEventBase
    {
        public Troop troop;
        public SkillInstance skill;
        public Troop targetTroop;
        public BuildingBase targetBuilding;
        public Cell spellCell;
        public int criticalFactor;
        private bool isAction = false;
        readonly SkillTimelineInstance performer = new();
        private float time = 0;
        private bool isCritWindowShown = false;
        private float critWindowTime = 0;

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
            this.time = 0;
            IsDone = false;
        }
        public override void Enter(Scenario scenario)
        {
            isAction = false;
            time = 0;
            isCritWindowShown = false;
            critWindowTime = 0;

            // 显示技能效果
            if (IsVisible())
            {
                if (!skill.IsStrategy()) Sango.Core.San11.San11Sound.DrumTower(troop);
                GameMedia.Instance.PlaySfx(skill.IsStrategy() ? 91 : 75); // 5910F4, SE 79 vs 78
                troop.Render.SetSmokeShow(true);

                // 打开暴击窗口
                if(troop.IsPlayer)
                {
                    if (!skill.IsStrategy())
                    {
                        // 584EB7 compares the original officer index 118 (甘宁, PersonLibrary 119).
                        if (!skill.IsNormal())
                            Sango.Core.San11.San11Sound.Play(troop.Leader?.Id == 119 ? 114 : 25);
                        GameMedia.Instance.PlayPersonSay(troop.Leader, 2754);
                    }
                    Sango.Window.Instance.Open("window_skill_crit", this);
                }
            }

            if(!troop.IsPlayer)
            {
                if (!skill.IsNormal())
                    troop.Render?.ShowSkill(skill, false, true);
            }
        }

        public override void Exit(Scenario scenario)
        {
            performer.Reset();
            Sango.Window.Instance.Close("window_skill_crit");
            if (IsVisible())
            {
                troop.Render.SetSmokeShow(false);
            }
            if (isAction) GameEvent.OnSkillActionEnd?.Invoke(skill, spellCell, targetTroop, targetBuilding);
        }

        public override bool IsVisible()
        {
            return troop?.Render?.IsVisible() == true;
        }

        public override bool Update(Scenario scenario, float deltaTime)
        {
            if (!IsVisible() && !(isAction && !troop.IsAlive && performer.Playback?.HasTail == true))
            {
                performer.Skip(Action);
                troop?.Render?.SetAniShow(0);
                IsDone = true;
                return IsDone;
            }

            // 处理暴击窗口显示
            if (troop.IsPlayer)
            {
                if (!isCritWindowShown)
                {
                    critWindowTime += deltaTime;
                    if (critWindowTime >= 1f)
                    {
                        isCritWindowShown = true;

                        if (!skill.IsNormal())
                            troop.Render?.ShowSkill(skill, false, true);
                    }
                    return IsDone;
                }
            }
            IsDone = performer.Play(skill, spellCell, time, Action, true);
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
