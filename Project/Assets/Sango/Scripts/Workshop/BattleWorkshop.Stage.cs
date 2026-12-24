using System;
using System.Collections.Generic;
using Sango.Core.San11;
using Sango.Workshop;
using Sango.Render;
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
        internal MapTroopPreview MapActor { get; private set; }
        internal MapTroopPreview MapEnemy { get; private set; }
        bool compare;
        bool ShowingMap => !Tactics && (actor == null || compare);
        string previewError;
        readonly StageEffects effects = new();
        BattlePerformance preview;
        Action<BattleCue> previewSound;
        string previewResult;
        float orbit, zoom = 1;
        float drawnAge = -1, drawnOrbit, drawnZoom;
        string stageNote;
        Mesh ground;
        Material stageMaterial;
        MaterialPropertyBlock gridProps;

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
            gridProps = new MaterialPropertyBlock();
            ground = PreviewGrid();
        }

        static Mesh PreviewGrid()
        {
            var points = new List<Vector3>();
            var tris = new List<int>();
            void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int n = points.Count;
                points.AddRange(new[] { a, b, c, d });
                tris.AddRange(new[] { n, n+1, n+2, n, n+2, n+3 });
            }
            for (int i = -30; i <= 30; ++i)
            {
                float p = i * 2.5f;
                Face(new Vector3(p,0,-75), new Vector3(p,0,75), new Vector3(p+.035f,0,75), new Vector3(p+.035f,0,-75));
                Face(new Vector3(-75,0,p), new Vector3(75,0,p), new Vector3(75,0,p+.06f), new Vector3(-75,0,p+.06f));
            }
            var mesh = new Mesh { name = "舞台标尺" };
            mesh.SetVertices(points);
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
            San11Renderer.Free(ground);
            San11Renderer.Free(stageMaterial);
            ClearCast();
        }

        void ClearCast()
        {
            preview?.Dispose();
            preview = null;
            actor?.Dispose();
            enemy?.Dispose();
            MapActor?.Dispose();
            MapEnemy?.Dispose();
            actor = enemy = null;
            MapActor = MapEnemy = null;
            previewError = null;
            effects.Dispose();
        }

        MapTroopPreview GameModel(int id)
        {
            try
            {
                var type = common.TroopTypes.Get(id);
                Require(type != null, $"找不到兵种 {id}");
                return new MapTroopPreview(type, San11TroopLibrary.Enabled);
            }
            catch (Exception ex)
            {
                previewError = $"{TypeName(id)} · 兵模加载失败 · {ex.Message}";
                return null;
            }
        }

        // A missing or damaged override must not hide the opponent or block timeline editing.
        MapTroopPreview LoadSide(int id, out UnitVisual custom)
        {
            custom = null;
            try
            {
                var d = Load<UnitDesign>(UnitFile(id));
                if (d != null && d.enabled)
                {
                    d.Validate(id);
                    custom = new UnitVisual(d);
                    return null;
                }
            }
            catch (Exception ex) { Status($"{TypeName(id)} 自定义兵模不可用，已回退到游戏兵模 · {ex.Message}", true); }
            return GameModel(id);
        }

        void CompareModel()
        {
            if (!compare)
            {
                MapActor ??= GameModel(Unit.type);
                if (MapActor == null) { Status(previewError, true); return; }
            }
            compare = !compare;
            age = frameIndex = 0;
            Build();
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
            ClearCast();
            if (Tactics)
            {
                MapActor = LoadSide(Skill.troop, out actor);
                MapEnemy = LoadSide(opponent, out enemy);
                ResetPreview();
                return;
            }
            try
            {
                if (Unit.mesh ? Unit.model != null : Unit.motions[0].frames.Length > 0)
                    actor = new UnitVisual(Unit, imports);
            }
            catch (Exception ex)
            {
                if (strict) throw;
                Status(ex.Message, true);
            }
            if (ShowingMap) MapActor = GameModel(Unit.type);
        }

        void Zoom(float factor) => zoom = Mathf.Clamp(zoom * factor, .35f, 4);

        void ResetPreview()
        {
            preview?.Dispose();
            preview = new BattlePerformance(Score, effects);
            effects.Prepare(Score);
            previewSound ??= PlayPreviewSound;
            previewResult = $"模拟结算   ·   攻击 {Skill.atk}    攻城 {Skill.siege}    气力消耗 {Skill.energy}";
            SeekPreview(age);
        }

        void PlayPreviewSound(BattleCue cue)
        {
            if (IsSound(cue.sound, cue.originalSound)) BattlePerformance.PlaySound(cue);
            else Status($"无法播放音效 {cue.sound}，请检查音效库。", true);
        }

        void SeekPreview(float seconds)
        {
            preview?.Seek(seconds);
        }

        void Perform(UnitVisual unit, MapTroopPreview original, Vector3 center, Vector3 destination,
            BattlePerformance.Pose pose, Color team)
        {
            var heading = Quaternion.LookRotation(destination - center);
            float time = pose.active ? pose.age : age;
            center += pose.offset;
            if (unit == null) original?.Draw(stage, PreviewLayer, center, heading, pose.motion, time, pose.progress, team);
            else unit.Draw(stage, PreviewLayer, center, heading, pose.motion, time);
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
                    ? $"我方  {TypeName(Skill.troop)} · {(actor == null ? "游戏兵模" : "自定义")}       对方  {TypeName(opponent)} · {(enemy == null ? "游戏兵模" : "自定义")}"
                    : ShowingMap ? $"{TypeName(Unit.type)}   /   游戏兵模   /   {Actions[action]}   /   {zoom:0.0}×"
                    : $"自定义草稿   /   {Actions[action]}   /   {Unit.count} 人   /   {zoom:0.0}×";
            }
            drawnAge = age;
            drawnOrbit = orbit;
            drawnZoom = zoom;
            bool native = ShowingMap || (Tactics && (MapActor != null || MapEnemy != null));
            var rotation = Quaternion.Euler(native ? 32 : 24, orbit, 0);
            stage.orthographicSize = (native ? 12 : Tactics ? 8 : 10) / zoom;
            stage.transform.SetPositionAndRotation(Vector3.up * 2.4f - rotation * Vector3.forward * 72, rotation);
            gridProps.SetFloat("_Flat", 1);
            gridProps.SetColor("_Base", new Color32(30, 55, 60, 255));
            Graphics.DrawMesh(ground, Matrix4x4.Translate(Vector3.down * .1f), stageMaterial, PreviewLayer, stage, 0, gridProps, ShadowCastingMode.Off, false);
            if (!Tactics)
            {
                float sample = age >= Duration ? Mathf.Max(0, Duration - .001f) : age;
                var heading = Quaternion.Euler(0, 180, 0);
                if (ShowingMap)
                    MapActor?.Draw(stage, PreviewLayer, Vector3.zero, heading, action, sample, age / Duration, Color.white);
                else actor.Draw(stage, PreviewLayer, Vector3.zero, heading, action, sample);
                note.text = (ShowingMap ? previewError : actor.Error) ?? stageNote;
                return;
            }
            var from = Vector3.left * 11;
            var to = Vector3.right * 11;
            var frame = preview.Sample(age, from, to, stage, 1, PreviewLayer, true);
            Perform(actor, MapActor, from, to, frame.caster, Jade);
            Perform(enemy, MapEnemy, to, from, frame.target, Danger);
            stage.transform.position += rotation * frame.shake;
            caption.text = age >= Duration ? previewResult : frame.Line ?? "";
            note.text = previewError ?? preview.Error ?? actor?.Error ?? enemy?.Error ?? stageNote;
        }
    }
}
