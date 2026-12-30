using System;
using System.Collections.Generic;
using Sango.Core;
using Sango.Core.San11;
using UnityEngine;

namespace Sango.Render
{
    // One instance per visible cast. Only Settle may invoke the supplied combat
    // callback. Unit poses, audio and particle sampling never issue game orders.
    internal sealed class SchemePlayback : IDisposable
    {
        static readonly HashSet<SchemePlayback> live = new();
        readonly SkillInstance skill;
        readonly Troop caster;
        readonly SchemeResult result;
        readonly bool critical;
        readonly List<Cell> cells;
        readonly List<int> originalFlags;
        readonly SchemePlan plan;
        readonly List<(int id, float start, float end, Vector3 pos)> bursts = new();
        int cursor;
        float end, attackStart;
        CameraParticles screen;
        float screenStart;
        TroopCast attack;
        TroopRender attackSource, attackTarget;
        Vector3 facing;
        TroopReaction reaction;
        TroopRender reactionTarget;
        float reactionStart;
        bool CriticalAttack => critical && (StrategyType)skill.skill.strategyType == StrategyType.Fukuhei;
        bool disposed, hit, ownsFlat;
        internal bool ShowingFlat { get; private set; }
        internal SchemePlan Plan => plan;

        internal static SchemePlayback Begin(SkillInstance skill, Cell primary, SchemeResult result, bool critical)
        {
            if (skill.timeline != null || !TroopSchemePresentation.Supports(skill.skill)) return null;
            var show = new SchemePlayback(skill, primary, result, critical);
            live.Add(show);
            return show;
        }

        SchemePlayback(SkillInstance skill, Cell primary, SchemeResult result, bool critical)
        {
            this.skill = skill;
            caster = skill.master;
            this.result = result;
            this.critical = critical && result == SchemeResult.Success;
            var type = (StrategyType)skill.skill.strategyType;
            // Cosmetic choices use the cast serial, never the gameplay random stream.
            uint variant = unchecked((uint)skill.castSerial * 2654435761u);
            cells = Targets(skill, primary, type, result, this.critical, variant);
            originalFlags = cells.ConvertAll(c => c.troop?.StateFlags ?? 0);
            var troops = cells.ConvertAll(c => c.troop != null);
            plan = TroopSchemePresentation.Plan(type, result, this.critical, caster.IsPlayerControl,
                chain: skill.atkOffsetPoint?.Length > 4 && skill.atkOffsetPoint[0] == (int)SkillAttackOffsetType.DecaySpread,
                targetCount: cells.Count, hasTarget: !primary.IsEmpty(), alternate: (variant & 1) != 0,
                counter: skill.IsCounterScheme, targetPlayer: primary.troop?.IsPlayerControl == true,
                targetTroop: troops[0], troopTargets: troops, visualSeed: variant,
                chainReport: cells.Count > 1 && caster.HasFeature(67));
            end = plan.DurationMs * .001f;
            caster.FaceTo(primary);
        }

        internal static List<Cell> Targets(SkillInstance skill, Cell primary, StrategyType type,
            SchemeResult result, bool critical, uint variant)
        {
            var selected = new List<Cell>(7) { primary };
            if (result != SchemeResult.Success) return selected;
            var caster = skill.master;
            var affected = new List<Cell>(7);
            // Shares the cached DecaySpread roll with ResolveAction.
            skill.GetAttackCells(caster, primary, affected, true);
            if (type == StrategyType.Doushiuchi && primary.troop != null)
            {
                // The neighbouring units are actors only. The existing skill
                // decides which cells actually take damage when Settle runs.
                var adjacent = primary.GetNeighbors(c => c.troop?.IsAlive == true &&
                    caster.IsEnemy(c.troop) && !primary.troop.IsEnemy(c.troop));
                if (critical) selected.AddRange(adjacent);
                else if (adjacent.Count != 0) selected.Add(adjacent[(int)(variant % adjacent.Count)]);
                return selected;
            }
            foreach (var cell in affected)
            {
                if (cell == null || selected.Contains(cell) || cell.IsEmpty()) continue;
                // The independent damage branch for lightning also hits occupied
                // friendly cells when the scenario enables friendly fire.
                if (type == StrategyType.Rakurai)
                {
                    if (cell.troop != null && cell.troop.IsAlive && skill.canDamageTroop &&
                        (caster.IsEnemy(cell.troop) || skill.canDamageTeam || skill.forceDamageTeam) ||
                        cell.building != null && skill.canDamageBuilding &&
                        (caster.IsEnemy(cell.building) || skill.canDamageTeam)) selected.Add(cell);
                }
                else if (skill.IsValidSpellTarget(caster, cell)) selected.Add(cell);
            }
            return selected;
        }

        Cell At(int index) => index < 0 ? caster.cell : cells[index];
        Troop Actor(int index) => index < 0 ? caster : cells[index].troop;

        internal bool Play(float time, Action settle)
        {
            if (disposed) return true;
            var camera = Camera.main;
            while (cursor < plan.Events.Count && plan.Events[cursor].Ms <= time * 1000f)
            {
                var cue = plan.Events[cursor++];
                if (cue.Kind == SchemeCue.Settle)
                {
                    attack?.AdvanceSound(time - attackStart, 82, schemeAttack: true);
                    Settle(settle, cue.Ms * .001f);
                    if (disposed) return true; // synchronous scene reset
                    if (result == SchemeResult.Success)
                        ShowStatusChanges();
                    continue;
                }
                if (cue.Kind == SchemeCue.Attack)
                {
                    // Cross the old attack's impact even when an accelerated
                    // frame also starts the next strike.
                    SampleAttack(time, camera);
                    EndAttack();
                }
                Dispatch(cue);
            }
            if (ownsFlat) SampleFlat(time);
            SampleAttack(time, camera);
            SampleReaction(time);
            if (screen != null)
            {
                int tick = (int)((time - screenStart) * CameraParticles.Rate);
                if (tick >= screen.Duration)
                {
                    screen.Dispose();
                    screen = null;
                }
                else screen.Draw(tick);
            }
            if (camera && bursts.Count != 0)
            {
                float scale = (Scenario.Cur?.Map?.GridSize ?? 20f) / 20f;
                for (int i = bursts.Count - 1; i >= 0; --i)
                {
                    var b = bursts[i];
                    if (time >= b.end) bursts.RemoveAt(i);
                    else SchemeEffects.Shared.Draw(b.id, time - b.start, b.pos, scale, camera, 0);
                }
                SchemeEffects.Shared.Flush(camera, 0);
            }
            return time >= end;
        }

        void SampleFlat(float time)
        {
            ShowingFlat = TroopSkillCutIn.Sample(time);
            ownsFlat = TroopSkillCutIn.IsOpen;
        }

        void Burst(int id, float start, Vector3 position)
        {
            float until = start + SchemeEffects.Shared.Duration(id);
            bursts.Add((id, start, until, position));
            end = Mathf.Max(end, until);
        }

        // A lightning strike can remove a building before SetFire runs. Track
        // actual ignitions and destruction only during this cast's one callback.
        void Settle(Action apply, float start)
        {
            if (result != SchemeResult.Success ||
                (StrategyType)skill.skill.strategyType is not (StrategyType.Fire or StrategyType.Rakurai))
            {
                apply();
                return;
            }
            void Ignited(SkillInstance source, Fire fire)
            {
                if (disposed || source != skill || fire?.cell?.troop is not { ignoreFire: true } target ||
                    !target.HasFeature(63) || target.Render?.IsEffectVisible() != true) return;
                // 59254A..59256A: the fire deity's immunity has its own flash.
                Burst(86, start, fire.cell.Position);
                San11Sound.Play(97);
            }
            void Destroyed(Building building, Scenario scenario)
            {
                var center = building?.CenterCell;
                if (disposed || center == null || !cells.Contains(center) || building.IsCityBase() ||
                    BuildingTrapEffect.CanTrigger(building) || BuildingTrapEffect.IsChainHit(building) ||
                    !FogIntel.IsWorldPosVisible(center.Position)) return;
                // 5926F7 -> 591150. Explosive traps have their own detonation.
                Burst(92, start, center.Position);
                San11Sound.Play(59);
            }
            GameEvent.OnFireAdd += Ignited;
            GameEvent.OnBuildingDestroyed += Destroyed;
            try { apply(); }
            finally
            {
                GameEvent.OnFireAdd -= Ignited;
                GameEvent.OnBuildingDestroyed -= Destroyed;
            }
        }

        // 5920BD / 592F17 / 5939DC select the officer providing the skill.
        internal static Person Speaker(Troop troop, StrategyType type, bool counter)
        {
            int feature = counter ? 69 : type switch
            {
                StrategyType.Yojutsu => 71,
                StrategyType.Rakurai => 72,
                _ => 0
            };
            if (feature != 0 && troop.Leader?.HasFeature(feature) != true)
            {
                if (troop.Member1?.HasFeature(feature) == true) return troop.Member1;
                if (troop.Member2?.HasFeature(feature) == true) return troop.Member2;
            }
            return troop.Leader;
        }

        bool Changed(int index, TroopStateFlag flag)
        {
            var target = cells[index].troop;
            return target != null && (originalFlags[index] & (int)flag) == 0 && target.HasStateFlag(flag);
        }

        void ShowStatusChanges()
        {
            switch ((StrategyType)skill.skill.strategyType)
            {
                case StrategyType.Gihou:
                case StrategyType.Kakuran:
                case StrategyType.Yojutsu:
                    for (int i = 0; i < cells.Count; ++i)
                    {
                        int text = Changed(i, TroopStateFlag.Escape) ? 0x16E4 :
                            Changed(i, TroopStateFlag.Chaos) ? 0x16D6 : 0;
                        if (text != 0)
                            cells[i].troop.Render?.ShowSchemeResult(ResultText(text), Color.white);
                    }
                    break;
            }
        }

        internal static bool Recovered(int before, int after) =>
            (before & ~after & (int)(TroopStateFlag.Chaos | TroopStateFlag.Escape)) != 0;

        void Dispatch(SchemeEvent cue)
        {
            if (cue.Kind == SchemeCue.Voice && cue.Target >= 0 && cue.Id is 66 or 68 &&
                (StrategyType)skill.skill.strategyType == StrategyType.Yojutsu)
            {
                // 5922ED / 59232E: use the first unit that actually changed
                // state. Each buff has its own chance and may have been resisted.
                int first = -1, affected = -1;
                for (int i = 0; i < cells.Count; ++i)
                {
                    if (Actor(i) == null) continue;
                    if (first < 0) first = i;
                    if (!Changed(i,TroopStateFlag.Escape) && !Changed(i,TroopStateFlag.Chaos)) continue;
                    affected = i;
                    break;
                }
                if (first < 0) return;
                cue = new SchemeEvent(cue.Ms, cue.Kind, affected < 0 ? 70 : cue.Id, affected < 0 ? first : affected);
            }
            var cell = At(cue.Target);
            if (cell == null || !FogIntel.IsWorldPosVisible(cell.Position)) return;
            var actor = Actor(cue.Target);
            // 4AD8BF: no recovery effect on an unaffected neighbour. A critical
            // cast can also heal wounded soldiers without curing a condition.
            if ((cue.Kind == SchemeCue.Effect && cue.Id == 60 ||
                 cue.Kind == SchemeCue.Message && cue.Id == 0x1BDC) &&
                (actor == null || !Recovered(originalFlags[cue.Target], actor.StateFlags))) return;
            float start = cue.Ms * .001f;
            switch (cue.Kind)
            {
                case SchemeCue.Sound:
                case SchemeCue.GlobalSound:
                    if (cue.Id is 2 or 3 && !Changed(0, TroopStateFlag.Escape) && !Changed(0, TroopStateFlag.Chaos)) break;
                    San11Sound.Play(cue.Id);
                    break;
                case SchemeCue.Voice:
                    San11Sound.Voice(cue.Target == -1 ?
                        Speaker(caster, (StrategyType)skill.skill.strategyType, skill.IsCounterScheme) :
                        actor?.Leader, cue.Id);
                    break;
                case SchemeCue.Flat:
                    TroopSkillCutIn.Show(cue.Id, start, 1f);
                    ownsFlat = true;
                    break;
                case SchemeCue.Portrait:
                    San11Sound.TacticCritical(caster.Leader);
                    TroopSkillCutIn.Show(caster, start, TroopSkillCutIn.TacticSeconds);
                    ownsFlat = true;
                    break;
                case SchemeCue.Opening:
                    caster.Render?.ShowSkill(skill, false, critical);
                    break;
                case SchemeCue.Message:
                    // Status speech waits for the actual buff transition (immunity
                    // and stack extensions must not announce a new condition).
                    if (cue.Id is 0x16E4 or 0x16D6) break;
                    if (cue.Id is 0x1D96 or 0x1D97)
                        caster.Render?.ShowSchemeResult(cue.Id == 0x1D97 ? "反计" : "连环", Color.cyan);
                    else if (result == SchemeResult.Detected)
                        cells[0].troop?.Render?.ShowSchemeResult("识破", Color.cyan);
                    else if (result == SchemeResult.Failed)
                        caster.Render?.ShowSkill(skill, true, false);
                    else
                        actor?.Render?.ShowSchemeResult(ResultText(cue.Id), Color.white);
                    break;
                case SchemeCue.Effect:
                    if (cue.Id == CameraParticles.SchemeCriticalId &&
                        (screen = SchemeEffects.Shared.OpenCritical(Game.Instance.RootCanvas)) != null)
                    {
                        screenStart = start;
                        end = Mathf.Max(end, start + screen.Duration / (float)CameraParticles.Rate);
                        break;
                    }
                    Burst(cue.Id, start, cell.Position);
                    break;
                case SchemeCue.Attack:
                    BeginAttack(Actor(cue.Id), actor, cell.Position, start);
                    break;
                case SchemeCue.Reaction:
                    BeginReaction(actor, cue.Id, start);
                    break;
            }
        }

        // Use the Infinity map's short captions instead of putting raw message
        // numbers or untranslated dialogue templates in the troop nameplate.
        internal static string ResultText(int id) => id switch
        {
            0x1B76 or 0x1B82 => "起火",
            0x1BA5 => "火已扑灭",
            0x1BDC => "镇静",
            0x1BF8 => "伏兵",
            0x1C1B => "内讧",
            0x1C3E or 0x1C4B => "落雷",
            0x16E4 => "伪报",
            0x16D6 => "混乱",
            _ => string.Empty
        };

        void BeginAttack(Troop from, Troop to, Vector3 point, float start)
        {
            if (from?.Render?.IsEffectVisible() != true || to?.Render?.IsEffectVisible() != true) return;
            attackSource = from.Render;
            attackTarget = to.Render;
            facing = attackSource.GetForward();
            attackSource.FaceTo(point);
            attackStart = start;
            hit = false;
            var unit = attackSource.MapUnit;
            if (!unit || !unit.Ready) return;
            var move = unit.library.Resolve(1, unit.IsShip, false);
            if (move == null) return;
            attack = new TroopCast(unit, move, point, CriticalAttack, false);
            attack.TargetAt(point, attackTarget.MapUnit, false, to);
            if (attackTarget.MapUnit)
                attack.PracticeHit(attackTarget.MapUnit, point, attackTarget.MapUnit.Count, false, false);
        }

        void SampleAttack(float time, Camera camera)
        {
            if (attackSource == null) return;
            float age = time - attackStart;
            if (attack != null)
            {
                attack.AdvanceSound(age, 82, schemeAttack: true);
                attack.Sample(age, camera);
            }
            else
            {
                // Workshop units and the legacy renderer have their own poses.
                attackSource.StagePose(2, age, Mathf.Clamp01(age / TroopCast.Hit), Vector3.zero);
                if (age >= TroopCast.Hit && attackTarget.IsEffectVisible())
                {
                    float elapsed = age - TroopCast.Hit;
                    if (!hit)
                    {
                        hit = true;
                        if (CriticalAttack) San11Sound.Play(103);
                        else GameMedia.Instance.PlaySfx(82);
                        int id = CriticalAttack ? 44 : 36;
                        float start = attackStart + TroopCast.Hit;
                        Burst(id, start, attackTarget.GetPosition());
                    }
                    attackTarget.StagePose(3, elapsed, Mathf.Clamp01(elapsed / .5f), Vector3.zero);
                }
            }
            if (age * 1000f >= TroopSchemePresentation.AttackMs) EndAttack();
        }

        void EndAttack()
        {
            if (attack != null) attack.Finish();
            else
            {
                attackSource?.ClearStagePose();
                attackTarget?.ClearStagePose();
            }
            attackSource?.SetForward(facing);
            attack = null;
            attackSource = attackTarget = null;
        }

        // 592E0E -> 570B40: each struck formation plays action 29 for a
        // second. ResolveAction owns losses, so staging never removes soldiers.
        void BeginReaction(Troop actor, int action, float start)
        {
            EndReaction();
            if (actor?.Render?.IsEffectVisible() != true) return;
            reactionStart = start;
            reactionTarget = actor.Render;
            var unit = reactionTarget.MapUnit;
            if (!unit || !unit.Ready || !unit.sheet || unit.Owner != null) return;
            var position = unit.transform.position;
            reaction = new TroopReaction(unit, actor, position, unit.transform.forward, action);
            reaction.Resolve(action, position, unit.Count);
            unit.Reaction = reaction;
        }

        void SampleReaction(float time)
        {
            if (reactionTarget == null) return;
            float age = time - reactionStart;
            if (age >= 1f) EndReaction();
            else if (reaction != null) reaction.elapsed = age * TroopReaction.Duration;
            else reactionTarget.StagePose(3, age, age, Vector3.zero);
        }

        void EndReaction()
        {
            if (reaction != null) reaction.Release();
            else reactionTarget?.ClearStagePose();
            reaction = null;
            reactionTarget = null;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            live.Remove(this);
            screen?.Dispose();
            screen = null;
            EndAttack();
            EndReaction();
            if (ownsFlat) TroopSkillCutIn.Close();
            ownsFlat = ShowingFlat = false;
            bursts.Clear();
        }

        internal static void CancelAll()
        {
            if (live.Count > 0) foreach (var show in new List<SchemePlayback>(live)) show.Dispose();
            SchemeEffects.ReleaseMap();
        }
    }
}
