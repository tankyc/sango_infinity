using System.Collections.Generic;
using Sango.Render;
using UnityEngine;

namespace Sango.Core
{
    /// <summary>每次出手一个表演器。技能只持有配置，事件持有本次播放状态。</summary>
    public class SkillTimelineInstance
    {
        SkillTimeline timeline;
        SkillInstance skill;
        Workshop.BattlePerformance performance;
        internal TroopCast Playback { get; private set; }
        int cursor;
        bool started, settled, soundPlayed;
        public float Duration => timeline?.workshop?.duration ?? timeline?.duration ?? 2.5f;

        public void Init(SkillTimeline timeline, SkillInstance skillInstance)
        {
            Reset();
            this.timeline = timeline;
            skill = skillInstance;
        }

        // The event supplies the success/critical roll. Never roll a second time
        // in a timeline callback, even on a skipped frame or a synchronous reset.
        void Settle(System.Action action)
        {
            if (settled) return;
            settled = true;
            action?.Invoke();
        }

        internal void Skip(System.Action action)
        {
            if (performance?.Finished == true) return;
            Release();
            Settle(action);
        }

        internal bool Play(SkillInstance instance, Cell cell, float time, System.Action action, bool critical, bool mapVisuals = true)
        {
            if (!started)
            {
                started = true;
                skill = instance;
                timeline = skill.timeline;
                var master = skill.master;
                master.FaceTo(cell);
                // Cache the same probability roll for area visuals and ResolveAction.
                var cells = new List<Cell>();
                skill.GetAttackCells(master, cell, cells, true);
                if (timeline == null && mapVisuals)
                {
                    Playback = TroopCast.Begin(skill, cell, cells, critical);
                    if (Playback != null) master.Render.SetSmokeShow(false);
                }
                if (timeline?.workshop == null && Playback == null)
                {
                    if (master.Render?.IsVisible() == true) GameMedia.Instance.PlaySfx(skill.skill.actionSound);
                    if (timeline == null)
                    {
                        if (mapVisuals && master.Render?.IsEffectVisible() == true)
                        {
                            if (skill.IsStrategy()) San11.San11Sound.Play(San11.San11Sound.StrategyAttack((StrategyType)skill.skill.strategyType));
                            if (master.IsPlayerControl && skill.Id is 29 or 30)
                                San11.San11Sound.Play(skill.Id == 29 ? 121 : 120);
                        }
                        skill.PlaySkillVisual(master, cell, cells);
                    }
                }
            }

            if (timeline != null)
                return ProcessEvents(skill.master, cell, time, action);

            if (skill.skill.kind == 2)
            {
                // The native attack and its effects finish first. Casualty and
                // displacement reactions require the committed result.
                if (!settled)
                {
                    Playback?.AdvanceSound(time, skill.skill.actionSound);
                    Playback?.Sample(time, Camera.main, deferReaction: true);
                    if (time < Duration) return false;
                    Settle(action);
                }
                return Playback == null || Playback.SettlementComplete(time - Duration, Camera.main);
            }

            // Normal attacks and strategies retain their original impact clocks.
            if (mapVisuals && !soundPlayed &&
                (skill.Id == 29 && time >= 2.15f || skill.Id == 30 && time >= 1.475f))
            {
                soundPlayed = true;
                if (skill.master.Render?.IsEffectVisible() == true)
                    San11.San11Sound.Play(skill.Id == 29 ? 85 : 81);
            }
            if (skill.Id is 29 or 30)
            {
                // 落雷 522、妖术 524 的施法与效果时间。
                if (time > (skill.Id == 29 ? 3.82f : 3.3f)) Settle(action);
                return time > (skill.Id == 29 ? 4.6f : 4.5f);
            }
            Playback?.AdvanceSound(time, skill.skill.actionSound);
            if (time > TroopCast.Hit) Settle(action);
            Playback?.Sample(time, Camera.main);
            return time > Duration;
        }

        public bool ProcessEvents(Troop troop, Cell spellCell, float time, System.Action action)
        {
            if (timeline == null) return false;
            if (timeline.workshop != null)
            {
                if (settled) return true;
                performance ??= new Workshop.BattlePerformance(timeline.workshop);
                var current = performance;
                if (current.Play(troop, spellCell, time)) Settle(action);
                return current.Finished;
            }

            // Legacy tactic scripts can contain separate damage, offset and effect
            // events. ResolveAction already performs all three in the correct order.
            bool tactic = skill?.skill?.kind == 2;
            while (cursor < timeline.events.Count && timeline.events[cursor].time <= time)
            {
                var cue = timeline.events[cursor++];
                if (tactic && cue is SkillTimelineEvent_ExecuteDamage or SkillTimelineEvent_ExecuteOffset or SkillTimelineEvent_ExecuteEffect)
                    continue;
                if (cue is SkillTimelineEvent_ExecuteDamage && action != null) Settle(action);
                else cue.Execute(skill, troop, spellCell);
            }
            if (time < Duration) return false;
            if (tactic) Settle(action);
            return true;
        }

        void Release()
        {
            if (started) skill?.master?.Render?.SetAniShow(0);
            performance?.Dispose();
            performance = null;
            Playback?.Finish();
            Playback = null;
        }

        public void Reset()
        {
            Release();
            cursor = 0;
            started = settled = soundPlayed = false;
        }
    }
}
