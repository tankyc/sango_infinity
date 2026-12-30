using Sango.Core;
using Sango.Manager;
using UnityEngine;


namespace Sango.Render
{
    public class TroopMoveEvent : RenderEventBase
    {
        public Troop troop;
        public Cell start;
        public Cell dest;
        public bool isLastMove;
        public System.Action doneAction;
        int soundChannel = -1;
        TroopMoveEvent next;
        TroopMarchEffects march;
        float elapsed;
        internal System.Action onInterrupted;
        internal System.Func<bool> isCancelled;

        // A fog step can commit occupancy and still have a successor. Link
        // only steps that were actually queued, including those from doneAction.
        internal void Follow(ref TroopMoveEvent previous)
        {
            if (previous != null) previous.next = this;
            previous = this;
        }

        public void Init(Troop troop, Cell start, Cell dest, bool isLastMove, System.Action doneAction)
        {
            this.troop = troop;
            this.start = start;
            this.dest = dest;
            this.isLastMove = isLastMove;
            this.doneAction = doneAction;
            IsDone = false;
        }

        public override void Enter(Scenario scenario)
        {
            if (isCancelled?.Invoke() == true) { IsDone = true; return; }
            troop.skillRenderEvent = null;
            troop.Render?.March(true);
            if (IsVisible())
            {
                troop.Render.SetSmokeShow(true);
                if (TroopMarchEffects.Applies(troop, dest.IsWater) &&
                    SchemeEffects.Shared.Duration(TroopMarchEffects.Effect) > 0)
                    march ??= new TroopMarchEffects();
                else
                {
                    march?.Stop();
                    march = null;
                    var type = dest.IsWater ? troop.WaterTroopType : troop.LandTroopType;
                    soundChannel = GameMedia.Instance.PlaySfxLoop((type ?? troop.TroopType).moveSound);
                }
            }
        }

        public override void Exit(Scenario scenario)
        {
            try
            {
                if (isCancelled?.Invoke() != true)
                {
                    troop.Render?.March(false);
                    if (isLastMove || !IsDone) troop.Render?.SetSmokeShow(false);
                }
            }
            finally
            {
                AudioManager.Instance.StopLoopSfx(soundChannel);
                soundChannel = -1;
                if (march != null)
                {
                    if (IsDone && next != null && troop.IsAlive && IsVisible() && isCancelled?.Invoke() != true)
                    {
                        next.march = march;
                        next.elapsed = elapsed;
                    }
                    else march.Stop();
                    march = null;
                }
                if (!IsDone) onInterrupted?.Invoke();
            }
        }

        public override bool IsVisible()
        {
            return troop.Render?.IsVisible() == true;
        }

        public override bool Update(Scenario scenario, float deltaTime)
        {
            if (IsDone) return true;
            Vector3 destPosition = dest.Position;
            Vector3 startPosition = start.Position;
            Vector3 dir = destPosition - startPosition;
            dir.y = 0;
            dir.Normalize();

            if (!troop.IsAlive)
            {
                IsDone = true;
                doneAction?.Invoke();
                return IsDone;
            }

            if (!IsVisible() || Input.GetMouseButtonDown(0))
            {
                march?.Cancel();
                march = null;
                troop.Render?.SetForward(dir);
                troop.UpdateCell(dest, start, isLastMove);
                IsDone = true;
                doneAction?.Invoke();
                return IsDone;
            }

            Vector3 newPos = troop.Render.GetPosition() + dir * (GameVariables.TroopMoveSpeed * deltaTime);

            if (Vector3.Dot(newPos - destPosition, dir) >= 0)
            {
                newPos = destPosition;

                troop.Render?.SetForward(dir);
                troop.Render.SetPosition(newPos);
                troop.UpdateCell(dest, start, isLastMove);
                IsDone = true;
                doneAction?.Invoke();
                return IsDone;
            }
            else
            {
                newPos.y = MapRender.QueryHeight(newPos);
                troop.Render?.SetForward(dir);
                troop.Render.SetPosition(newPos);
                if (march != null)
                {
                    elapsed += deltaTime;
                    march.Sample(troop.Render, true, elapsed, scenario.Map.GridSize / 20f);
                }
                return IsDone;
            }
        }
    }
}
