using Sango.Core;
using Sango.Core.San11;
using UnityEngine;

namespace Sango.Render
{
    // 5978D9 -> 570BA0 -> 564030, action 29. Capture before ChangeTroops can
    // remove the map model. A queued reaction must never drive its next owner.
    internal sealed class TrapHitReaction
    {
        const int Action = 29;
        const float HitSeconds = 1.1f;
        internal const float Duration = HitSeconds * 2; // 5671A8 state 45, 565798 state 55

        readonly Troop troop;
        readonly Cell cell;
        readonly TroopRender render;
        readonly San11MapUnit unit;
        readonly TroopReaction reaction;
        readonly Person speaker;
        readonly Vector3 position;
        readonly int line;
        bool started, staged, released;

        internal TrapHitReaction(Troop troop)
        {
            if (troop?.Render?.IsEffectVisible() != true) return;
            this.troop = troop;
            cell = troop.cell;
            render = troop.Render;
            unit = render.MapUnit;
            position = unit ? unit.transform.position : render.GetPosition();
            speaker = troop.Leader;
            uint seed = unchecked((uint)(troop.Id * 7919 + troop.troops));
            line = 66 + new TroopSchemePresentation.VisualRolls(seed).Next(2);
            if (unit && unit.Ready && unit.sheet)
                reaction = new TroopReaction(unit, troop, position, unit.transform.forward, Action);
        }

        bool SameModel => troop.IsAlive && troop.Render == render && render.MapObject &&
                          ReferenceEquals(render.MapUnit, unit);

        // Tails can overlap the next cast. Claim a free model just once, and
        // never reattach a previous hit after it was released or superseded.
        internal static bool TryAttach(TroopReaction hit)
        {
            var actor = hit.actor;
            if (!actor || actor.Owner != null || actor.Reaction != null || hit.Resolved) return false;
            hit.Resolve(Action, hit.Start, actor.Count);
            actor.Reaction = hit;
            return true;
        }

        bool CanStage => SameModel && (!unit || unit.Owner == null && unit.Reaction == null);

        internal void Sample(float age, Camera camera, float scale)
        {
            if (released || troop == null || age < 0) return;
            if (age >= Duration || MapRender.Instance.IsTopView || !FogIntel.IsWorldPosVisible(position))
            {
                Release();
                return;
            }

            if (!started)
            {
                started = true;
                // 5B1190 zeroes +0/+70 and sets +8 to -1. With 570BC4's
                // voice flag this selects 5660BE..56611A even on a critical cast.
                San11Sound.Play(60);
                San11Sound.Voice(speaker, line);
                if (reaction != null)
                {
                    if (!troop.IsAlive)
                    {
                        reaction.detached = true;
                        reaction.Resolve(Action, position, 0);
                    }
                    else if (SameModel && troop.cell == cell && render.IsEffectVisible()) TryAttach(reaction);
                }
            }
            SchemeEffects.Shared.Draw(36, age, position, scale, camera, 0);

            if (reaction != null)
            {
                reaction.elapsed = age * (TroopReaction.Duration / Duration);
                if (reaction.detached)
                    reaction.Draw(camera, age, casualtiesOnly: true);
                else if (reaction.Resolved && (!SameModel || troop.cell != cell || !unit || unit.Owner != null ||
                         unit.Reaction != reaction || !render.IsEffectVisible()))
                    reaction.Release();
            }
            else if (age < HitSeconds && CanStage && troop.cell == cell && render.IsEffectVisible())
            {
                staged = true;
                render.StagePose(3, age, age / HitSeconds, Vector3.zero);
            }
            else ClearPose();
        }

        void ClearPose()
        {
            if (staged && CanStage) render.ClearStagePose();
            staged = false;
        }

        internal void Release()
        {
            if (released) return;
            released = true;
            reaction?.Release();
            ClearPose();
        }
    }
}
