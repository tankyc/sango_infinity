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
        // Optional map units and workshop models can have no native TroopCast.
        // They still use the shared attack call and impact particles.
        readonly List<Vector3> criticalTargets = new();
        Vector3 criticalOrigin;
        bool criticalFallback, strikePlayed;
        static Workshop.StageEffects criticalEffects;

        internal static void ReleaseMapEffects()
        {
            criticalEffects?.Dispose();
            criticalEffects = null;
        }
        internal TroopCast Playback { get; private set; }
        int cursor, revision;
        bool started, settled, skipped, soundPlayed;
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
            if (skipped || performance?.Finished == true) return;
            skipped = true;
            Release();
            Settle(action);
        }

        internal bool Play(SkillInstance instance, Cell cell, float time, System.Action action, bool critical, bool mapVisuals = true)
        {
            if (skipped) return true;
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
                    // Custom shells keep their own attack animation. The shared
                    // cast samples the visual volley, strike and impact at their
                    // normal times, so the legacy arrow/cyclone must not run too.
                    if (Playback?.CustomSource == true) master.Render?.SetAniShow(1, skill.IsRange());
                    else if (Playback != null) master.Render.SetSmokeShow(false);
                    else if (critical && skill.skill.kind == 2 &&
                        skill.skill.visualType is "Melee" or "Range" or "CyclonSkill")
                    {
                        criticalFallback = true;
                        criticalOrigin = master.cell.Position;
                        foreach (var affected in cells)
                        {
                            var target = affected?.troop;
                            if (target?.IsAlive == true && skill.canDamageTroop &&
                                (master.IsEnemy(target) || skill.canDamageTeam || skill.forceDamageTeam))
                                criticalTargets.Add(affected.Position);
                        }
                    }
                }
                if (timeline?.workshop == null && Playback == null)
                {
                    if (!criticalFallback && master.Render?.IsVisible() == true)
                        GameMedia.Instance.PlaySfx(skill.skill.actionSound);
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
                    if (criticalFallback) SampleCritical(time);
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

        void SampleCritical(float time)
        {
            var camera = Camera.main;
            float scale = (Scenario.Cur?.Map?.GridSize ?? 20f) / 20f;
            void Draw(int id, float age, Vector3 position)
            {
                if (!camera) return;
                criticalEffects ??= new Workshop.StageEffects(appliedOnly: true);
                if (age < criticalEffects.Get(id)?.Duration)
                    criticalEffects.Draw(id, age, position, Quaternion.identity, scale, camera, 0);
            }
            if (FogIntel.IsWorldPosVisible(criticalOrigin)) Draw(78, time, criticalOrigin);
            if (!strikePlayed && time >= TroopCast.StrikeTime(TroopSpellSkillEvent.TacticAction(skill.Id)))
            {
                strikePlayed = true;
                if (skill.master.Render?.IsEffectVisible() == true)
                    GameMedia.Instance.PlaySfx(skill.skill.actionSound);
            }
            if (time < TroopCast.Hit) return;
            foreach (var target in criticalTargets)
            {
                if (!FogIntel.IsWorldPosVisible(target)) continue;
                if (!soundPlayed) San11.San11Sound.Play(103);
                soundPlayed = true;
                Draw(44, time - TroopCast.Hit, target);
            }
        }

        public bool ProcessEvents(Troop troop, Cell spellCell, float time, System.Action action)
        {
            if (skipped) return true;
            if (timeline == null) return false;
            if (timeline.workshop != null)
            {
                if (settled) return true;
                performance ??= new Workshop.BattlePerformance(timeline.workshop);
                var current = performance;
                if (current.Play(troop, spellCell, time)) Settle(action);
                return current.Finished;
            }

            // A supplied resolver owns damage, displacement, effects and cost.
            // Keep the authored impact for ordinary casts and the end for tactics.
            int currentRevision = revision;
            bool tactic = skill?.skill?.kind == 2;
            while (cursor < timeline.events.Count && timeline.events[cursor].time <= time)
            {
                var cue = timeline.events[cursor++];
                if ((tactic || action != null) && cue is SkillTimelineEvent_ExecuteDamage or SkillTimelineEvent_ExecuteOffset or SkillTimelineEvent_ExecuteEffect)
                {
                    if (!tactic && cue is SkillTimelineEvent_ExecuteDamage) Settle(action);
                }
                else cue.Execute(skill, troop, spellCell);
                // A synchronous reset or next cast owns its own cursor and clock.
                if (currentRevision != revision || skipped) return true;
            }
            if (time < Duration) return false;
            // Legacy visual-only scripts must commit just like a skipped cast.
            if (action != null) Settle(action);
            return true;
        }

        void Release()
        {
            criticalFallback = strikePlayed = false;
            criticalTargets.Clear();
            if (started) skill?.master?.Render?.SetAniShow(0);
            performance?.Dispose();
            performance = null;
            Playback?.Finish();
            Playback = null;
        }

        public void Reset()
        {
            revision++;
            Release();
            cursor = 0;
            started = settled = skipped = soundPlayed = false;
        }
    }
}
