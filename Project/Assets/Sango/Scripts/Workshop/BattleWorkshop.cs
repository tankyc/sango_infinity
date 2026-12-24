using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Sango.Core;
using Sango.Core.San11;
using Sango.Workshop;
using UnityEngine;
using UnityEngine.UI;
using IO = System.IO;
using static Sango.Workshop.WorkshopData;

namespace Sango.UI
{
    /// <summary>Runtime authors share one draft, one stage and a reversible editing history.</summary>
    public sealed partial class BattleWorkshop : MonoBehaviour
    {
        static BattleWorkshop instance;
        ScenarioCommonData common;
        internal UnitDesign Unit { get; private set; }
        internal BattleSkill Skill { get; private set; }
        bool Tactics => Skill != null;
        BattleScore Score => Skill.score;
        BattleCue Selected => selection >= 0 && selection < Score.cues.Count ? Score.cues[selection] : null;
        UnitDesign.Motion Motion => Unit.motions[action];
        readonly Dictionary<string, byte[]> imports = new();
        readonly List<string> undo = new(), redo = new();
        string saved;
        int selection = -1, action, frameIndex, page;
        bool playing, loop = true, rules, recovered;
        float age, speed = 1;
        float Duration => Tactics ? Score.duration : ShowingMap ? (MapActor?.Duration(action) ?? 2f)
            : Unit.mesh ? (actor?.Model?.Duration(Motion.animation) ?? 2f)
            : Unit.Playback(action).Duration;
        int opponent = 3;
        EffectEditor editingEffect;
        int effectKey = -1;
        bool effectPending;
        static readonly string[] Actions = { "待机", "行军", "近战", "受击", "远程" };
        static readonly int[] ActionOrder = { 0, 1, 2, 4, 3 };
        static readonly string[] Lanes = { "我方", "对方", "特效", "音效", "字幕", "震屏", "命中" };
        static readonly string[] Anchors = { "我方", "对方", "飞向对方" };
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        static string F(float n) => n.ToString("0.###", Invariant);
        string Snapshot() => JsonConvert.SerializeObject(Tactics ? (object)Skill : Unit);

        public static BattleWorkshop Show(bool tactics)
        {
            if (instance) return instance;
            return Show(tactics, GameData.Instance.LoadNewCommonData());
        }

        internal static BattleWorkshop Show(bool tactics, ScenarioCommonData data)
        {
            if (instance) return instance;
            var root = new GameObject("BattleWorkshop", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)) { layer = 5 };
            try
            {
                var canvas = root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 31990;
                var scaler = root.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1280, 768);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
                var e = instance = root.AddComponent<BattleWorkshop>();
                e.common = data;
                e.InitUI();
                e.InitStage();
                e.Open(tactics, tactics ? e.SkillIds().FirstOrDefault() : e.Types().FirstOrDefault());
                return e;
            }
            catch
            {
                if (instance) instance.Close();
                else San11Renderer.Free(root);
                throw;
            }
        }

        int[] Types() => common.TroopTypes.objects.Keys.Where(k => k > 0).OrderBy(k => k).ToArray();
        string TypeName(int id) => $"{id}  {common.TroopTypes.Get(id)?.Name ?? "未知兵种"}";
        int[] SkillIds()
        {
            var ids = common.Skills.objects.Values.Where(s => s.kind == 2).Select(s => s.Id).ToList();
            if (IO.Directory.Exists(Root))
                foreach (var f in IO.Directory.GetFiles(Root, "skill_*.json"))
                    if (int.TryParse(IO.Path.GetFileNameWithoutExtension(f).Substring(6), out int id) && id > 0 && id <= 999999) ids.Add(id);
            return ids.Distinct().OrderBy(i => i).ToArray();
        }

        static T ReadDraft<T>(string file, Action<T> validate, out bool broken) where T : class
        {
            broken = false;
            try
            {
                var value = Load<T>(file);
                if (value != null) validate(value);
                return value;
            }
            catch (Exception ex) when (ex is JsonException || ex is IO.InvalidDataException || ex is IO.IOException)
            {
                broken = true;
                return null;
            }
        }

        static BattleSkill ReadSkill(int id, out bool broken) => ReadDraft<BattleSkill>(SkillFile(id), d =>
        {
            d.Validate();
            Require(d.id == id, "战法编号不一致");
        }, out broken);

        string SkillLabel(int id)
        {
            var d = ReadSkill(id, out bool broken);
            return $"{id}  {(broken ? "作品损坏" : d?.name ?? common.Skills.Get(id)?.Name)}";
        }

        internal void Open(bool tactics, int id)
        {
            bool broken;
            if (tactics)
            {
                int type = Types().FirstOrDefault(k => common.TroopTypes.Get(k).skills?.Contains(id) == true);
                if (type == 0) type = Types().FirstOrDefault();
                var draft = ReadSkill(id, out broken);
                if (draft == null && common.Skills.Get(id) is Skill original) draft = BattleSkill.From(original, type);
                if (draft == null) draft = new BattleSkill { id = id > 0 ? id : 1001, troop = type, created = true };
                draft.Validate();
                Require(id == 0 || draft.id == id, "战法编号不一致");
                Skill = draft;
                Unit = null;
                opponent = Types().FirstOrDefault(k => k != draft.troop);
                if (opponent == 0) opponent = draft.troop;
            }
            else
            {
                Require(id > 0, "未加载兵种表");
                var draft = ReadDraft<UnitDesign>(UnitFile(id), d => d.Validate(id), out broken)
                    ?? new UnitDesign { type = id, name = common.TroopTypes.Get(id).Name };
                draft.Validate(id, false);
                Unit = draft;
                Skill = null;
            }
            recovered = broken;
            compare = !tactics && !Unit.enabled;
            Dismiss();
            undo.Clear();
            redo.Clear();
            imports.Clear();
            selection = -1;
            frameIndex = action = page = 0;
            rules = false;
            age = 0;
            zoom = 1;
            orbit = tactics ? 0 : 25;
            playing = !tactics;
            saved = Snapshot();
            Status(tactics ? "点轨道名添加片段，拖动调整时机。完整预演会播放音效、命中提示和模拟结算。" : "拖动舞台旋转视角，滚轮缩放。导入序列帧或 GLB 后可与游戏兵模对照。");
            ReloadStage();
            Build();
            if (broken) Status("作品损坏，已载入默认草稿。保存时会在原目录备份损坏文件（.bak）。", true);
        }

        void Change(Action mutate, bool reload = false)
        {
            string before = Snapshot();
            bool wasEnabled = !Tactics && Unit.enabled;
            try
            {
                mutate();
                if (Tactics) Skill.Validate();
                else Unit.Validate(Unit.type, false);
                if (!Tactics)
                {
                    compare = wasEnabled != Unit.enabled && !Unit.enabled;
                    if (compare && actor != null && MapActor == null) MapActor = GameModel(Unit.type);
                }
                if (reload) ReloadStage(true);
                if (!Tactics) actor?.CheckFormation();
                Remember(before);
                age = Mathf.Min(age, Duration);
                Build();
            }
            catch
            {
                Restore(before);
                throw;
            }
        }

        void Remember(string before)
        {
            if (before == Snapshot()) return;
            if (Tactics) ResetPreview();
            undo.Add(before);
            if (undo.Count > 30) undo.RemoveAt(0);
            redo.Clear();
        }

        void Restore(string text)
        {
            if (Tactics) Skill = JsonConvert.DeserializeObject<BattleSkill>(text);
            else Unit = JsonConvert.DeserializeObject<UnitDesign>(text);
            compare = !Tactics && !Unit.enabled;
            age = 0;
            frameIndex = 0;
            ReloadStage();
            Build();
        }

        void History(List<string> from, List<string> to)
        {
            if (from.Count == 0) return;
            to.Add(Snapshot());
            var next = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            Restore(next);
        }

        internal void Save()
        {
            if (Tactics)
            {
                Skill.Validate();
                Require(common.TroopTypes.Check(Skill.troop), "所选兵种不存在");
                foreach (var c in Score.cues)
                {
                    if (c.kind == CueKind.Effect) Require(effects.Get(c.effect) != null, effects.Error);
                    if (c.kind == CueKind.Sound && (c.originalSound || GameMedia.Instance.MediaData.Count > 0))
                        Require(IsSound(c.sound, c.originalSound), $"音效 {c.sound} 不存在或不是音效资源");
                }
                WorkshopData.Save(SkillFile(Skill.id), Skill, recovered);
            }
            else
            {
                Unit.Validate(Unit.type);
                Require(actor != null, "请先成功加载兵模");
                actor.CheckFormation();
                if (Unit.effect >= 0) Require(effects.Get(Unit.effect) != null, effects.Error);
                Unit.Save(imports, recovered);
            }
            recovered = false;
            saved = Snapshot();
            Build();
            Status("已保存到 CustomEdit / BattleWorkshop · " + (Tactics ? "重新加载剧本后生效" : "下次加载该兵种时生效"));
        }

        void Library()
        {
            if (!Tactics) ChooseType(id => Confirm(() => Open(false, id)));
            else
            {
                var ids = SkillIds();
                Pick("战法库", ids.Select(SkillLabel).ToArray(),
                    i => Confirm(() => Open(true, ids[i])));
            }
        }

        void NewSkill()
        {
            var ids = SkillIds();
            int id = 1001;
            while (ids.Contains(id) || common.Skills.Check(id)) id++;
            Open(true, id);
            rules = true;
            saved = null;
            Build();
        }

        void Confirm(Action accept)
        {
            if (saved == Snapshot()) { accept(); return; }
            var box = Modal("有未保存的修改", 200);
            Btn(box, "放弃修改", 22, 96, 188, 62, () => { Dismiss(); accept(); }, Danger);
            Btn(box, "保存并继续", 222, 96, 224, 62, () => { Save(); Dismiss(); accept(); }, Jade);
        }

        void ChooseType(Action<int> done)
        {
            var ids = Types();
            Pick("选择兵种", ids.Select(TypeName).ToArray(), i => done(ids[i]));
        }

        void LaunchEffect(int key)
        {
            playing = false;
            effectKey = key;
            editingEffect = EffectLibrary.ValidKey(key) ? EffectEditor.Show(new EffectLibrary(), key) : EffectEditor.Show();
            stage.enabled = false;
            effectPending = true;
        }

        void LinkEffect(int key)
        {
            Change(() =>
            {
                if (Tactics) Selected.effect = key;
                else Unit.effect = key;
            }, true);
        }

        void Effects()
        {
            var savedKeys = new EffectLibrary().SavedKeys();
            var ids = savedKeys.Concat(Enumerable.Range(0, 246)).Concat(Enumerable.Range(1000, 347)).Distinct().ToArray();
            Pick("特效库 · 已保存 / 模板 / 平面", ids.Select(k => savedKeys.Contains(k) ? $"作品  {k}" : k >= 1000 ? $"平面  {k}" : $"模板  {k}").ToArray(),
                i => LinkEffect(ids[i]));
        }

        internal void Import(string[] paths, bool model, bool texture, bool append)
        {
            if (paths == null || paths.Length == 0) return;
            if (!model && !texture) Require(action == 0 || Unit.motions[0].frames.Length > 0, "请先为待机动作导入序列帧");
            Require(paths.Length <= (model || texture ? 1 : 512), "素材数量越界");
            var pending = new Dictionary<string, byte[]>();
            long size = imports.Values.Sum(b => (long)b.Length);
            paths = paths.OrderBy(p => p, Comparer<string>.Create(NaturalOrder)).ToArray();
            var ordered = new List<string>(paths.Length);
            foreach (var path in paths)
            {
                var b = Read(path, (model ? 48 : 16) << 20);
                size += b.Length;
                Require(size <= 192L << 20, "本次草稿已达 192 MB，请先保存并重开");
                string key = Guid.NewGuid().ToString("N");
                pending.Add(key, b);
                ordered.Add(key);
            }
            ApplyImport(pending, () =>
            {
                if (model)
                {
                    Unit.model = ordered[0];
                    Unit.mesh = true;
                    foreach (var m in Unit.motions) m.animation = -1;
                }
                else if (texture) Unit.texture = ordered[0];
                else Motion.SetFrames(ordered.ToArray(), null, append);
            });
            Status(model ? $"模型已载入 · {actor.Model.Vertices} 顶点 · {actor.Model.Names.Count} 个动作" :
                texture ? "已替换基础色贴图" : $"已按文件名数字顺序导入 {paths.Length} 帧");
        }

        void ApplyImport(Dictionary<string, byte[]> pending, Action apply)
        {
            foreach (var p in pending) imports.Add(p.Key, p.Value);
            try
            {
                Change(() =>
                {
                    apply();
                    age = frameIndex = 0;
                }, true);
            }
            catch
            {
                foreach (string key in pending.Keys) imports.Remove(key);
                throw;
            }
            playing = true;
        }

        void Browse(bool model = false, bool texture = false, bool append = false, bool atlas = false)
        {
            playing = false;
            void SelectedFiles(string[] paths)
            {
                if (paths == null || paths.Length == 0 || string.IsNullOrWhiteSpace(paths[0])) return;
                if (atlas) ShowAtlas(paths[0]);
                else Import(paths, model, texture, append);
            }
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            var paths = WindowDialog.OpenFileDialog(model ? "选择 Blender 导出的 GLB" : texture ? "选择模型贴图" : atlas ? "选择图集" : "选择序列帧（可多选）",
                model ? "glTF 2.0|*.glb;*.blg" : "图片|*.png;*.jpg;*.jpeg", !model && !texture && !atlas);
            SelectedFiles(paths);
#elif UNITY_EDITOR
            if (!model && !texture && !atlas)
            {
                string dir = UnityEditor.EditorUtility.OpenFolderPanel("序列帧文件夹", "", "");
                if (!string.IsNullOrEmpty(dir)) Folder(dir, append);
                return;
            }
            var path = UnityEditor.EditorUtility.OpenFilePanel("选择素材", "", model ? "glb,blg" : "png,jpg,jpeg");
            SelectedFiles(new[] {path});
#else
            if (model) InputBox("GLB 文件路径", "", path => Import(new[] {path}, true, false, false));
            else NativeImagePicker.PickImage(path => { if (this) Safe(() => SelectedFiles(new[] {path})); },
                null, error => { if (this) Status(error, true); });
#endif
        }

        void Folder(string dir, bool append = false)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            var paths = IO.Directory.EnumerateFiles(dir).Where(p => new[] { ".png", ".jpg", ".jpeg" }
                .Contains(IO.Path.GetExtension(p).ToLowerInvariant())).Take(513).ToArray();
            Require(paths.Length > 0, "未找到 PNG 或 JPG 序列帧");
            Import(paths, false, false, append);
        }

        void Update()
        {
            if (editingEffect)
            {
                if (editingEffect.Document != null) effectKey = editingEffect.Document.key;
                return;
            }
            if (effectPending)
            {
                effectPending = false;
                ReloadStage();
                if (EffectLibrary.ValidKey(effectKey) && IO.File.Exists(new EffectLibrary().FileName(effectKey)))
                {
                    var panel = Modal("引用刚编辑的特效 " + effectKey + "？", 200);
                    Btn(panel, "引用特效", 24, 96, 262, 62, () => { Dismiss(); LinkEffect(effectKey); }, Jade);
                }
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape)) { if (modal) Dismiss(); else Exit(); return; }
            atlasTick?.Invoke();
            if (!modal && Input.GetKeyDown(KeyCode.Space)) Toggle();
            if (playing && !modal) AdvancePreview(Time.unscaledDeltaTime * speed);
            DrawStage();
            UpdateClock();
        }

        internal void AdvancePreview(float delta)
        {
            float next = age + delta;
            age = Mathf.Min(next, Duration);
            preview?.Advance(age, null, previewSound);
            if (age < Duration) return;
            if (!loop) { playing = false; return; }
            age = (next - Duration) % Duration;
            preview?.Seek(0);
            preview?.Advance(age, null, previewSound);
        }

        void ReplayPerformance()
        {
            age = 0;
            loop = false;
            playing = true;
            ResetPreview();
            Build();
        }

        void Toggle()
        {
            if (age >= Duration) { age = 0; SeekPreview(0); }
            playing = !playing;
        }

        void Exit() => Confirm(Close);

        // The stage camera is outside the canvas. EditMode can destroy the canvas
        // without invoking OnDestroy, so release both through the same close path.
        internal void Close()
        {
            gameObject.SetActive(false);
            ReleaseResources();
            San11Renderer.Free(gameObject);
        }

        void OnDestroy() => ReleaseResources();

        bool released;
        void ReleaseResources()
        {
            if (released) return;
            released = true;
            if (instance == this) instance = null;
            ReleaseAtlas();
            ReleaseStage();
        }
    }
}
