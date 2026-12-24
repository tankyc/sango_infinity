using System;
using System.Collections.Generic;
using Sango.Core.San11;
using Sango.Workshop;
using UnityEngine;
using UnityEngine.Rendering;
using static Sango.Workshop.WorkshopData;

namespace Sango.UI
{
    public sealed partial class BattleWorkshop
    {
        const int PreviewLayer = 30;
        Camera stage;
        internal Camera PreviewCamera => stage;
        RenderTexture target;
        UnitVisual actor, enemy;
        readonly StageEffects effects = new();
        float orbit, zoom = 1;
        float drawnAge = -1, drawnOrbit, drawnZoom;
        string stageNote;
        Mesh marker, ground;
        Material stageMaterial;
        MaterialPropertyBlock markerProps;

        void InitStage()
        {
            // Keep the world camera outside the scaled UI hierarchy when the canvas refits.
            var go = new GameObject("兵模预览", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            stage = go.GetComponent<Camera>();
            stage.orthographic = true;
            stage.nearClipPlane = .1f;
            stage.farClipPlane = 200;
            stage.cullingMask = 1 << PreviewLayer;
            stage.clearFlags = CameraClearFlags.SolidColor;
            stage.backgroundColor = new Color32(20, 39, 44, 255);
            stage.allowHDR = false;
            stageMaterial = new Material(Resources.Load<Shader>("WorkshopUnit"));
            markerProps = new MaterialPropertyBlock();
            marker = PreviewMesh(false);
            ground = PreviewMesh(true);
        }

        // A neutral pair of formations lets authors rehearse before either type has an asset.
        static Mesh PreviewMesh(bool floor)
        {
            var points = new List<Vector3>();
            var colors = new List<Color>();
            var tris = new List<int>();
            void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color tint)
            {
                int n = points.Count;
                points.AddRange(new[] { a, b, c, d });
                colors.AddRange(new[] { tint, tint, tint, tint });
                tris.AddRange(new[] { n, n+1, n+2, n, n+2, n+3 });
            }
            void Ring(Vector3 center, float r, float top, float h, Color color, float tilt = 0)
            {
                var q = Quaternion.Euler(tilt, 0, 0);
                for (int i = 0; i < 10; i++)
                {
                    var a = Quaternion.Euler(0, i * 36, 0) * Vector3.forward;
                    var b = Quaternion.Euler(0, (i + 1) * 36, 0) * Vector3.forward;
                    var end = center + q * Vector3.up * h;
                    Face(center + q*a*r, center + q*b*r, end + q*b*top, end + q*a*top, color);
                    Face(end, end + q*a*top, end + q*b*top, end, color);
                }
            }
            if (floor)
            {
                Color line = new Color32(30, 55, 60, 0);
                for (int i = -30; i <= 30; ++i)
                {
                    float p = i * 2.5f;
                    Face(new Vector3(p,0,-75), new Vector3(p,0,75), new Vector3(p+.035f,0,75), new Vector3(p+.035f,0,-75), line);
                    Face(new Vector3(-75,0,p), new Vector3(75,0,p), new Vector3(75,0,p+.06f), new Vector3(-75,0,p+.06f), line);
                }
            }
            else
            {
                Color metal = new Color32(88, 111, 128, 0), trim = new Color32(239, 204, 134, 0);
                Color dark = new Color32(40, 49, 59, 0), cloth = Color.white;
                Ring(new Vector3(-.24f,0,.15f), .19f, .17f, .72f, dark);
                Ring(new Vector3(.24f,0,-.15f), .19f, .17f, .72f, dark);
                Ring(Vector3.up*.52f, .62f, .42f, .63f, cloth);
                Ring(Vector3.up*1.12f, .45f, .58f, .65f, metal);
                Ring(Vector3.up*1.18f, .5f, .5f, .12f, trim);
                Ring(Vector3.up*1.74f, .56f, .46f, .18f, cloth);
                Ring(Vector3.up*1.9f, .37f, .37f, .47f, trim);
                Ring(Vector3.up*2.25f, .51f, .45f, .14f, dark);
                Ring(Vector3.up*2.39f, .47f, .12f, .38f, metal);
                Ring(Vector3.up*2.72f, .19f, .06f, .42f, cloth);
                Ring(new Vector3(-.45f,1.26f,.42f), .58f, .49f, .16f, trim, 90);
                Ring(new Vector3(-.45f,1.26f,.59f), .48f, .08f, .17f, cloth, 90);
                var basePoint = new Vector3(.55f,.2f,-.48f);
                Ring(basePoint, .055f, .055f, 3.45f, trim, 24);
                Ring(basePoint + Quaternion.Euler(24,0,0) * Vector3.up * 3.45f, .16f, 0, .65f, metal, 24);
            }
            var mesh = new Mesh { name = floor ? "舞台标尺" : "排演兵" };
            mesh.SetVertices(points);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            return mesh;
        }

        void ReleaseStage()
        {
            if (stage)
            {
                stage.enabled = false;
                stage.targetTexture = null;
                San11Renderer.Free(stage.gameObject);
            }
            San11Renderer.Free(target);
            San11Renderer.Free(marker);
            San11Renderer.Free(ground);
            San11Renderer.Free(stageMaterial);
            actor?.Dispose();
            enemy?.Dispose();
            effects.Dispose();
        }

        UnitVisual Preview(int id)
        {
            var d = Load<UnitDesign>(UnitFile(id));
            if (d == null || !d.enabled) return null;
            d.Validate(id);
            return new UnitVisual(d);
        }

        void ReloadStage(bool strict = false)
        {
            drawnAge = -1;
            if (!target || target.height != (Tactics ? 484 : 864))
            {
                stage.targetTexture = null;
                San11Renderer.Free(target);
                target = new RenderTexture(1696, Tactics ? 484 : 864, 24) { name = "Battle preview" };
                stage.targetTexture = target;
            }
            actor?.Dispose();
            actor = null;
            enemy?.Dispose();
            enemy = null;
            effects.Dispose();
            try
            {
                if (Tactics)
                {
                    actor = Preview(Skill.troop);
                    enemy = Preview(opponent);
                }
                else if (Unit.mesh ? Unit.model != null : Unit.motions[0].frames.Length > 0)
                    actor = new UnitVisual(Unit, imports);
            }
            catch (Exception ex)
            {
                if (strict) throw;
                Status(ex.Message, true);
            }
        }

        void Zoom(float factor) => zoom = Mathf.Clamp(zoom * factor, .35f, 4);

        void Pawn(Vector3 center, Quaternion heading, Color color, int pose, float time)
        {
            markerProps.SetColor("_Base", color);
            markerProps.SetFloat("_Flat", 0);
            for (int i = 0; i < 9; i++)
            {
                float bounce = pose == 0 ? 0 : Mathf.Abs(Mathf.Sin(time * 9)) * .55f;
                var p = center + heading * new Vector3((i % 3 - 1) * 3.5f, bounce, (i / 3 - 1) * 3.2f + (i % 3 == 1 ? .9f : 0));
                var matrix = Matrix4x4.TRS(p, heading * Quaternion.Euler(pose == 2 ? 23 : pose == 3 ? -25 : 0, 0, 0), Vector3.one);
                Graphics.DrawMesh(marker, matrix, stageMaterial, PreviewLayer, stage, 0, markerProps, ShadowCastingMode.Off, false);
            }
        }

        void Perform(UnitVisual unit, Vector3 center, Vector3 destination, CueKind lane)
        {
            int motion = 0;
            float time = age;
            var heading = Quaternion.LookRotation(destination - center);
            foreach (var cue in Score.cues)
            {
                if (cue.kind != lane || !cue.Active(age)) continue;
                time = age - cue.time;
                motion = cue.motion;
                center += BattlePerformance.Offset(cue, time / cue.length, destination - center, 1);
            }
            if (unit == null) Pawn(center, heading, lane == CueKind.Caster ? Jade : Danger, motion, time);
            else unit.Draw(stage, PreviewLayer, center, heading, motion, time);
        }

        void DrawStage()
        {
            if (!stage || !body) return;
            if (age == drawnAge && orbit == drawnOrbit && zoom == drawnZoom && target.IsCreated())
            {
                // The UI can keep sampling the last render texture while paused.
                if (stage.enabled) stage.enabled = false;
                return;
            }
            if (!stage.enabled) stage.enabled = true;
            if (drawnAge < 0 || drawnZoom != zoom)
            {
                stageNote = Tactics
                    ? $"我方  {TypeName(Skill.troop)}{(actor == null ? "（示意）" : "")}       对方  {TypeName(opponent)}{(enemy == null ? "（示意）" : "")}"
                    : actor == null ? "示意队列  ·  等待导入素材" : $"{Actions[action]}    /    {Unit.count} 人    /    {zoom:0.0}×";
            }
            drawnAge = age;
            drawnOrbit = orbit;
            drawnZoom = zoom;
            var rotation = Quaternion.Euler(24, orbit, 0);
            stage.orthographicSize = (Tactics ? 8 : 10) / zoom;
            stage.transform.SetPositionAndRotation(Vector3.up * 2.4f - rotation * Vector3.forward * 72, rotation);
            string line = "";
            markerProps.SetFloat("_Palette", 1);
            markerProps.SetFloat("_Flat", 1);
            markerProps.SetColor("_Base", Color.white);
            Graphics.DrawMesh(ground, Matrix4x4.Translate(Vector3.down * .1f), stageMaterial, PreviewLayer, stage, 0, markerProps, ShadowCastingMode.Off, false);
            if (!Tactics)
            {
                if (actor != null)
                {
                    float sample = age >= Duration ? Mathf.Max(0, Duration - .001f) : age;
                    actor.Draw(stage, PreviewLayer, Vector3.zero, Quaternion.Euler(0, 180, 0), action, sample);
                }
                else Pawn(Vector3.zero, Quaternion.Euler(0, 180, 0), Muted, action, age);
                note.text = actor?.Error ?? stageNote;
                return;
            }
            var from = Vector3.left * 11;
            var to = Vector3.right * 11;
            Perform(actor, from, to, CueKind.Caster);
            Perform(enemy, to, from, CueKind.Target);
            foreach (var c in Score.cues)
            {
                if (!c.Active(age)) continue;
                switch (c.kind)
                {
                    case CueKind.Effect: BattlePerformance.Effect(effects, c, age - c.time, from, to, stage, 1, PreviewLayer, true); break;
                    case CueKind.Caption: line = c.text; break;
                    case CueKind.Shake: stage.transform.position += rotation * BattlePerformance.Shake(c, age - c.time); break;
                }
            }
            caption.text = line;
            note.text = effects.Error ?? actor?.Error ?? enemy?.Error ?? stageNote;
        }
    }
}
