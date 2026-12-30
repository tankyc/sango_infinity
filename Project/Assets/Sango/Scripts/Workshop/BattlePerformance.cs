using System;
using System.Linq;
using Sango.Core;
using Sango.Core.San11;
using Sango.Render;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Sango.Workshop
{
    // A score can be sampled on either stage. Only the cast owner can settle combat.
    internal sealed class BattlePerformance : IDisposable
    {
        readonly BattleCue[] points;
        internal static readonly Action<BattleCue> PlaySound = cue => WorkshopData.PlaySound(cue.sound, cue.originalSound);
        static readonly System.Collections.Generic.HashSet<BattlePerformance> active = new();
        readonly BattleScore score;
        readonly StageEffects effects;
        readonly bool ownsEffects;
        int cursor;
        TroopRender caster, target;
        Vector3 from, to;
        Text caption;
        Camera shaking;
        Vector3 shake, savedPosition;
        bool moved, initialized, disposed;
        internal bool Finished => disposed;
        internal string Error => effects.Error;
        internal float Duration => score.duration;

        // A queue reset can discard an active child event without calling Exit.
        internal static void CancelAll()
        {
            foreach (var item in active.ToArray()) item.Dispose();
        }

        internal BattlePerformance(BattleScore data, StageEffects stage = null)
        {
            data.Validate();
            score = data;
            ownsEffects = stage == null;
            effects = stage ?? new StageEffects();
            points = data.cues.Where(c => c.Point).OrderBy(c => c.time).ToArray();
        }

        // A seek is silent. A restart includes the zero-time cues exactly once.
        internal void Seek(float time)
        {
            cursor = 0;
            if (time <= 0) return;
            while (cursor < points.Length && points[cursor].time <= time) cursor++;
        }

        internal void Advance(float time, Action hit, Action<BattleCue> sound)
        {
            while (!Finished && cursor < points.Length && points[cursor].time <= time)
            {
                var c = points[cursor++];
                if (c.kind == CueKind.Hit) hit?.Invoke();
                else sound?.Invoke(c);
            }
        }

        internal static Vector3 Offset(BattleCue cue, float t, Vector3 span, float scale)
        {
            float w = Mathf.Sin(Mathf.PI * Mathf.Clamp01(t));
            return w * (span * cue.advance + Vector3.up * (cue.rise * scale));
        }

        internal static Vector3 Shake(BattleCue cue, float age)
        {
            float a = cue.intensity * (1 - Mathf.Clamp01(age / cue.length));
            return new Vector3(Mathf.Sin(age * 109), Mathf.Cos(age * 87), 0) * a;
        }

        internal static Quaternion EffectHeading(BattleCue cue, Vector3 delta)
        {
            // Match TroopCast: project melee onto the ground, keep the trajectory
            // for flying effects and arrow impacts, and leave stationary bursts upright.
            if (cue.anchor != 2 && cue.effect != 67)
            {
                if (cue.effect is 36 or 44 or 45 or 46 or 65 or 78 or 82 or 88) return Quaternion.identity;
                delta.y = 0;
            }
            return delta.sqrMagnitude <= .001f ? Quaternion.identity : Quaternion.LookRotation(delta);
        }

        internal static void Effect(StageEffects fx, BattleCue c, float age, Vector3 a, Vector3 b,
            Camera camera, float scale, int layer, bool preview)
        {
            Vector3 pos = c.anchor switch
            {
                0 => a, 1 => b, 2 => Vector3.Lerp(a, b, age / c.length),
                _ => Vector3.Lerp(a, b, c.strikeFraction)
            };
            if (!preview && !FogIntel.IsWorldPosVisible(pos)) return;
            fx.Draw(c.effect, age, pos + Vector3.up * (c.rise * scale), EffectHeading(c, b - a),
                scale * c.scale, camera, layer);
        }

        internal readonly struct Pose
        {
            internal readonly int motion;
            internal readonly float age, progress;
            internal readonly Vector3 offset;
            internal readonly bool active;

            internal Pose(BattleCue c, float time, Vector3 span, float scale)
            {
                active = true;
                motion = c.motion;
                age = time - c.time;
                progress = age / c.length;
                offset = Offset(c, progress, span, scale);
            }

            internal void Apply(TroopRender unit)
            {
                if (active) unit.StagePose(motion, age, progress, offset);
                else unit.ClearStagePose();
            }
        }

        internal struct Frame
        {
            internal Pose caster, target;
            internal string caption, hit;
            internal Vector3 shake;
            internal string Line => string.IsNullOrEmpty(hit) ? caption :
                string.IsNullOrEmpty(caption) ? hit : caption + "   ·   " + hit;
        }

        // Both cameras consume the same poses, effect clock, impact, captions and shake.
        internal Frame Sample(float time, Vector3 a, Vector3 b, Camera camera, float scale, int layer, bool preview)
        {
            Frame frame = default;
            if (disposed || time >= Duration) return frame;
            foreach (var c in score.cues)
            {
                float age = time - c.time;
                if (c.kind == CueKind.Hit && age >= 0 && age < .45f) frame.hit = c.hitText;
                if (!c.Active(time)) continue;
                switch (c.kind)
                {
                    case CueKind.Caster: frame.caster = new Pose(c, time, b - a, scale); break;
                    case CueKind.Target: frame.target = new Pose(c, time, a - b, scale); break;
                    case CueKind.Effect: Effect(effects, c, age, a, b, camera, scale, layer, preview); break;
                    case CueKind.Caption: frame.caption = c.text; break;
                    case CueKind.Shake: frame.shake = Shake(c, age) * scale; break;
                }
            }
            return frame;
        }

        // Return true only when crossing the end naturally, never after cancellation.
        internal bool Play(Troop troop, Cell cell, float time)
        {
            if (Finished) return false;
            if (!initialized)
            {
                active.Add(this);
                initialized = true;
                caster = troop.Render;
                target = cell.troop?.Render;
                from = troop.cell.Position;
                to = cell.Position;
            }
            bool visible = caster?.IsEffectVisible() == true;
            Advance(time, null, visible ? PlaySound : null);
            if (Finished) return false;
            if (time >= Duration)
            {
                // Damage can kill either actor or reset the render queue synchronously.
                // Clear poses and close the gate before handing control back to combat.
                Dispose();
                return true;
            }
            var cam = Camera.main;
            if (!visible || !cam) { Clear(); return false; }
            float scale = (Scenario.Cur?.Map?.GridSize ?? 20) / 20f;
            var frame = Sample(time, from, to, cam, scale, 0, false);
            frame.caster.Apply(caster);
            if (target != null && target != caster)
            {
                if (target.IsEffectVisible()) frame.target.Apply(target);
                else target.ClearStagePose();
            }
            SetCaption(frame.Line);
            SetShake(cam, frame.shake);
            return false;
        }

        void SetCaption(string line)
        {
            if (!caption && !string.IsNullOrEmpty(line))
            {
                var root = new GameObject("战法字幕", typeof(RectTransform), typeof(Canvas));
                var canvas = root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 200;
                var child = new GameObject("Line", typeof(RectTransform), typeof(Text), typeof(Outline));
                child.transform.SetParent(root.transform, false);
                caption = child.GetComponent<Text>();
                caption.font = Resources.Load<Font>("siyuancn") ?? Resources.Load<Font>("kaiti");
                caption.alignment = TextAnchor.MiddleCenter;
                caption.color = new Color32(255, 222, 158, 255);
                caption.fontSize = Mathf.Clamp(Screen.height / 22, 18, 64);
                caption.raycastTarget = caption.supportRichText = false;
                var r = caption.rectTransform;
                r.anchorMin = new Vector2(.04f, .7f);
                r.anchorMax = new Vector2(.96f, .92f);
                r.sizeDelta = Vector2.zero;
            }
            if (caption) caption.text = line ?? "";
        }

        // Apply the offset only while rendering the map camera. Do not move its navigation target.
        void SetShake(Camera camera, Vector3 offset)
        {
            shake = offset;
            if (offset == Vector3.zero || shaking) return;
            shaking = camera;
            Camera.onPreCull += Before;
            Camera.onPostRender += After;
            RenderPipelineManager.beginCameraRendering += Begin;
            RenderPipelineManager.endCameraRendering += End;
        }
        void Begin(ScriptableRenderContext context, Camera camera) => Before(camera);
        void End(ScriptableRenderContext context, Camera camera) => After(camera);
        void Before(Camera camera)
        {
            if (camera != shaking || moved || shake == Vector3.zero) return;
            savedPosition = camera.transform.position;
            camera.transform.position += camera.transform.rotation * shake;
            moved = true;
        }
        void After(Camera camera)
        {
            if (camera != shaking || !moved || !camera) return;
            camera.transform.position = savedPosition;
            moved = false;
        }

        void Clear()
        {
            caster?.ClearStagePose();
            target?.ClearStagePose();
            SetCaption(null);
            shake = Vector3.zero;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            active.Remove(this);
            Clear();
            if (caption) San11Renderer.Free(caption.transform.parent.gameObject);
            After(shaking);
            Camera.onPreCull -= Before;
            Camera.onPostRender -= After;
            RenderPipelineManager.beginCameraRendering -= Begin;
            RenderPipelineManager.endCameraRendering -= End;
            if (ownsEffects) effects.Dispose();
        }
    }
}
