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
    // Sampling is reversible. Only the forward event cursor can request an actual combat action.
    internal sealed class BattlePerformance : IDisposable
    {
        readonly BattleCue[] points;
        static readonly Action<int> PlaySound = id => GameMedia.Instance.PlaySfx(id);
        static readonly System.Collections.Generic.HashSet<BattlePerformance> active = new();
        readonly BattleScore score;
        readonly StageEffects effects = new();
        int cursor;
        TroopRender caster, target;
        Vector3 from, to;
        Text caption;
        Camera shaking;
        Vector3 shake, savedPosition;
        bool moved, initialized, disposed;

        // A queue reset can discard an active child event without calling Exit.
        internal static void CancelAll()
        {
            foreach (var item in active.ToArray()) item.Dispose();
        }

        internal BattlePerformance(BattleScore data)
        {
            data.Validate();
            score = data;
            points = data.cues.Where(c => c.Point).OrderBy(c => c.time).ToArray();
        }

        internal void Advance(float time, Action hit, Action<int> sound)
        {
            // A hit can end the battle and synchronously cancel the remaining cues.
            while (!disposed && cursor < points.Length && points[cursor].time <= time)
            {
                var c = points[cursor++];
                if (c.kind == CueKind.Hit) hit?.Invoke();
                else sound?.Invoke(c.sound);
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

        internal static void Effect(StageEffects fx, BattleCue c, float age, Vector3 a, Vector3 b,
            Camera camera, float scale, int layer, bool preview)
        {
            var delta = b - a;
            Vector3 pos = c.anchor == 0 ? a : c.anchor == 1 ? b : Vector3.Lerp(a, b, age / c.length);
            if (!preview && !FogIntel.IsWorldPosVisible(pos)) return;
            var heading = delta.sqrMagnitude < .001f ? Quaternion.identity : Quaternion.LookRotation(delta);
            fx.Get(c.effect)?.Draw(age, pos + Vector3.up * (c.rise * scale), heading, camera.transform.rotation,
                scale * c.scale, null, default, null, camera, layer);
        }

        internal void Play(Troop troop, Cell cell, float time, Action hit)
        {
            if (disposed) return;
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
            Advance(time, hit, visible ? PlaySound : null);
            if (disposed) return;
            var cam = Camera.main;
            if (!visible || !cam || time >= score.duration) { Clear(); return; }
            float scale = (Scenario.Cur?.Map?.GridSize ?? 20) / 20f;
            bool first = false, second = false;
            string line = null;
            Vector3 nextShake = default;
            foreach (var c in score.cues)
            {
                if (!c.Active(time)) continue;
                float age = time - c.time, t = age / c.length;
                switch (c.kind)
                {
                    case CueKind.Caster:
                        first = true;
                        caster.StagePose(c.motion, age, t, Offset(c, t, to - from, scale));
                        break;
                    case CueKind.Target:
                        if (target == null || target == caster || !target.IsEffectVisible()) break;
                        second = true;
                        target.StagePose(c.motion, age, t, Offset(c, t, from - to, scale));
                        break;
                    case CueKind.Effect:
                        Effect(effects, c, age, from, to, cam, scale, 0, false);
                        break;
                    case CueKind.Caption: line = c.text; break;
                    case CueKind.Shake: nextShake = Shake(c, age) * scale; break;
                }
            }
            if (!first) caster.ClearStagePose();
            if (!second && target != caster) target?.ClearStagePose();
            SetCaption(line);
            SetShake(cam, nextShake);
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
            effects.Dispose();
        }
    }
}
