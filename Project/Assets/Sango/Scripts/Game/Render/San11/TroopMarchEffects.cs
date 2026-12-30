using Sango.Core;
using Sango.Core.San11;
using Sango.Manager;
using UnityEngine;
using Sample = Sango.Render.San11TroopEffect.Sample;

namespace Sango.Render
{
    // One owner for a continuous march, even when the game commits one cell at a time.
    internal sealed class TroopMarchEffects
    {
        internal const int Effect = 73, Sound = 88;
        SchemeEffects map;
        MarchTrail trail;
        System.Action stopSound;
        float since;

        // 5A3680 -> 56FFD0 -> 561B60 (+234). 562E00 checks the terrain
        // at the step target even when there are no hostile neighbours.
        internal static bool Applies(Troop troop, bool water)
        {
            // 565AC0 gives status effects 31 and 32 priority over 73.
            if (troop.isChaos || troop.isEscape) return false;
            if (water) return troop.ignoreWaterZOC || troop.auraIgnoreZOC;
            return (troop.ignoreLandZOC || troop.auraIgnoreZOC) && troop.LandTroopType?.IsMachine() != true;
        }

        internal void Sample(TroopRender body, bool enabled, float elapsed, float scale)
        {
            if (!enabled || body?.IsEffectVisible() != true)
            {
                if (enabled) Cancel();
                else Stop();
                since = elapsed;
                return;
            }
            var camera = MapRender.Instance.mapCamera?.camera;
            if (!camera) { Cancel(); since = elapsed; return; }

            var fx = SchemeEffects.Shared;
            if (map == null)
            {
                if (fx.Duration(Effect) <= 0) return;
                map = fx;
                map.Releasing += Cancel;
                trail = new MarchTrail(scale);
                // 564E90 switches to SE 88 only for an active FX 73 handle.
                stopSound = AudioManager.Instance.PlayEventLoop(San11Sound.Resource(Sound), 1f);
            }

            var forward = body.GetForward();
            var heading = forward == Vector3.zero ? Quaternion.identity : Quaternion.LookRotation(forward);
            float age = Mathf.Max(0, elapsed - since);
            trail.Advance(Mathf.FloorToInt(age * 60f), new Pose(body.GetPosition(), heading));
            fx.DrawMarch(trail, age, camera);
            fx.Flush(camera, 0);
        }

        internal void Stop()
        {
            if (map != null) map.FinishMarch(trail);
            Cancel();
        }

        internal void Cancel()
        {
            if (map != null) map.Releasing -= Cancel;
            map = null;
            trail = null;
            since = 0;
            stopSound?.Invoke();
            stopSound = null;
        }
    }

    // FX 73, LINK 198. Comparing stationary, translating and turning 60 Hz
    // captures shows two emitters that retain all or part of their birth pose.
    internal sealed class MarchTrail
    {
        internal const int MaxAge = 17;
        readonly Pose[] history = new Pose[MaxAge + 1];
        internal readonly float Scale;
        internal int Tick { get; private set; } = -1;
        internal Pose Current => history[Tick % history.Length];

        internal MarchTrail(float scale) => Scale = scale;

        internal void Advance(int tick, Pose pose)
        {
            // Interpolate skipped simulation ticks at low frame rates. Do not
            // overwrite the previous frame before sampling it on long strides.
            Pose from = Tick < 0 ? pose : Current;
            for (int t = Mathf.Max(Tick + 1, tick - MaxAge); t < tick; ++t)
            {
                float part = (t - Tick) / (float)(tick - Tick);
                // SetForward switches at a cell boundary. Rings born before
                // that tick must keep the incoming segment's direction.
                history[t % history.Length] = new Pose(Vector3.Lerp(from.position, pose.position, part), from.rotation);
            }
            Tick = tick;
            history[tick % history.Length] = pose;
        }

        // Wrap after the six-second capture, skipping the initial build-up.
        // Both the 3- and 6-tick emission phases survive the 300-tick wrap.
        internal static int Frame(int tick) => tick < 360 ? tick : 60 + (tick - 60) % 300;

        internal bool TryPose(int tick, ref Sample sample, ref int rings, ref int streaks, out Pose pose)
        {
            pose = Current;
            if (sample.image == 3)
            {
                // Newest first, visible one tick after spawning. 413480 stops
                // further births, leaving existing rings in world space.
                int birth = tick - (1 + tick % 6 + 6 * rings++);
                if (birth > Tick || birth < 0) return false;
                pose = history[birth % history.Length];
                return true;
            }
            if (tick > Tick) return false;
            if (sample.image == 24 && sample.type == 3 && sample.position.z == 10f)
            {
                // These streaks follow the centre but retain the emission axis.
                int birth = tick - (1 + tick % 3 + 3 * streaks++);
                var relative = Quaternion.Inverse(pose.rotation) * history[birth % history.Length].rotation;
                sample.right = relative * sample.right;
                sample.up = relative * sample.up;
            }
            return true;
        }

        internal void Draw(SchemeEffects.Clip clip, int tick, Camera camera,
            TroopBatch alpha, TroopBatch add, Vector4[] regions)
        {
            var data = clip.frames.GetData<Sample>();
            var view = camera.transform.rotation;
            var forward = view * Vector3.forward;
            int rings = 0, streaks = 0, frame = Frame(tick);
            for (int i = clip.starts[frame]; i < clip.starts[frame + 1]; ++i)
            {
                var sample = data[i];
                if (!TryPose(tick, ref sample, ref rings, ref streaks, out var pose)) continue;
                if (sample.image == 3 && !FogIntel.IsWorldPosVisible(pose.position)) continue;
                San11TroopEffect.AppendSample(sample, alpha, add, pose.position, pose.rotation,
                    view, forward, Scale, regions);
            }
        }
    }
}
