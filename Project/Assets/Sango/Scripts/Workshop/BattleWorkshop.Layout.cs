using System;
using System.Globalization;
using System.Linq;
using Sango.Core;
using Sango.Core.San11;
using Sango.Workshop;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using IO = System.IO;
using static Sango.Workshop.WorkshopData;

using Studio = Sango.Tools;

namespace Sango.UI
{
    public sealed partial class BattleWorkshop
    {
        static readonly Color32 Ink = Studio.StudioUI.Ink, Panel = Studio.StudioUI.Panel, Tile = Studio.StudioUI.Control,
            Jade = Studio.StudioUI.Jade, Gold = Studio.StudioUI.Gold, Paper = Studio.StudioUI.Paper,
            Muted = Studio.StudioUI.Muted, Danger = Studio.StudioUI.Danger;
        Font font;
        RectTransform frame, body, modal, inspector, playhead, ruler;
        Text status, clock, playLabel, caption, note;
        float row;
        const float Left = 848, Width = 380, Track = 752;

        static RectTransform Box(Transform parent, string name, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = 5 };
            var r = (RectTransform)go.transform;
            r.SetParent(parent, false);
            r.anchorMin = r.anchorMax = r.pivot = Vector2.up;
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(w, h);
            return r;
        }

        static RectTransform Fill(Transform parent, string name)
        {
            var r = Box(parent, name, 0, 0, 0, 0);
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            return r;
        }

        static RectTransform Paint(RectTransform r, Color color, bool hit = false)
        {
            var image = r.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = hit;
            return r;
        }

        Text Label(RectTransform r, string value, int size = 20, Color? color = null, TextAnchor align = TextAnchor.MiddleCenter)
        {
            var t = r.gameObject.AddComponent<Text>();
            t.font = font;
            t.color = color ?? Paper;
            t.alignment = align;
            t.text = value;
            t.supportRichText = t.raycastTarget = false;
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = 12;
            t.fontSize = t.resizeTextMaxSize = size;
            return t;
        }

        Text Btn(Transform p, string title, float x, float y, float w, float h, Action click, Color? accent = null)
        {
            var r = Paint(Box(p, title, x, y, w, h), accent ?? Tile, true);
            var button = r.gameObject.AddComponent<Button>();
            button.targetGraphic = r.GetComponent<Image>();
            Studio.StudioButtonSkin.Apply(button);
            button.onClick.AddListener(() => Safe(click));
            return Label(Box(r, "Text", 4, 0, w - 8, h), title, 19, accent.HasValue ? Ink : Paper);
        }

        void Safe(Action change)
        {
            try { change(); }
            catch (Exception ex) { Dismiss(); Status(ex.Message, true); }
        }
        void Status(string text, bool error = false)
        {
            status.color = error ? Danger : Muted;
            status.text = text;
        }

        static void Delete(RectTransform r)
        {
            if (!r) return;
            r.gameObject.SetActive(false);
            San11Renderer.Free(r.gameObject);
        }

        void InitUI()
        {
            font = Resources.Load<Font>("siyuancn") ?? Resources.Load<Font>("kaiti");
            Paint(Fill(transform, "Ink"), Ink, true);
            var safe = Fill(transform, "Safe");
            EditorMobileLayout.Install(safe, new Vector2(1280, 768));
            frame = Box(safe, "Board", 0, 0, 1280, 768);
            frame.anchorMin = frame.anchorMax = frame.pivot = Vector2.one * .5f;
            status = Label(Box(frame, "Status", 18, 725, 1244, 40), "", 18, Muted, TextAnchor.MiddleLeft);
        }

        void Build()
        {
            drawnAge = clockAge = -1;
            displayedFrame = -1;
            Delete(body);
            body = Fill(frame, "Workspace");
            var bar = Paint(Box(body, "Header", 0, 0, 1280, 70), Panel);
            Studio.StudioButtonSkin.Brand(Label(Box(bar, "Title", 14, 0, 150, 70), Tactics ? "战法编辑器" : "兵模编辑器", 25, Gold),
                Tactics ? Studio.StudioIcon.Flag : Studio.StudioIcon.Cube);
            Btn(bar, Tactics ? "战法库" : "兵种库", 170, 10, 102, 50, Library);
            string title = Tactics ? $"{Skill.id}   {Skill.name}" : $"{Unit.type}   {Unit.name}";
            Label(Box(bar, "Name", 286, 0, !Tactics && actor != null ? 236 : 298, 70), (saved == Snapshot() ? "" : "＊") + title, 22, Paper, TextAnchor.MiddleLeft);
            if (Tactics) Btn(bar, "新建", 588, 10, 74, 50, () => Confirm(NewSkill));
            else if (actor != null) Btn(bar, compare ? "看自定义" : "看游戏兵模", 530, 10, 132, 50, CompareModel);
            Btn(bar, Tactics ? "兵模编辑" : "战法编辑", 670, 10, 106, 50, () => Confirm(() =>
            {
                if (Tactics) { Open(false, Skill.troop); return; }
                var ids = SkillIds();
                int match = ids.FirstOrDefault(id => common.TroopTypes.Get(Unit.type)?.skills?.Contains(id) == true);
                Open(true, match > 0 ? match : ids.FirstOrDefault());
            }));
            Btn(bar, "撤销", 784, 10, 72, 50, () => History(undo, redo));
            Btn(bar, "重做", 864, 10, 72, 50, () => History(redo, undo));
            bool enabled = Tactics ? Skill.enabled : Unit.enabled;
            Btn(bar, enabled ? "已启用" : "已停用", 944, 10, 114, 50, () => Change(() =>
            {
                if (Tactics) Skill.enabled = !enabled;
                else Unit.enabled = !enabled;
            }), enabled ? Gold : null);
            Btn(bar, "保存", 1066, 10, 106, 50, Save, Jade);
            Btn(bar, "退出", 1180, 10, 84, 50, Exit);
            int h = Tactics ? 242 : 432;
            var screen = Box(body, "Stage", 14, 82, Left, h);
            screen.gameObject.AddComponent<RawImage>().texture = target;
            var pointer = screen.gameObject.AddComponent<UiDesignPointer>();
            pointer.move = e => orbit += e.delta.x * .35f;
            pointer.wheel = e => Zoom(Mathf.Pow(1.1f, e.scrollDelta.y));
            pointer.pinch = (_, _, factor) => Zoom(factor);
            caption = Label(Box(screen, "Subtitle", 88, 8, 672, 48), "", 28, Gold);
            note = Label(Box(screen, "Note", 14, h - 34, 805, 32), "", 16, Muted, TextAnchor.MiddleLeft);
            Btn(screen, "＋", 792, 10, 44, 42, () => Zoom(1.2f));
            Btn(screen, "－", 792, 58, 44, 42, () => Zoom(1 / 1.2f));
            Btn(screen, "复位", 782, 106, 54, 42, () => { orbit = Tactics ? 0 : 25; zoom = 1; });
            var transport = Paint(Box(body, "Playback", 14, 88 + h, Left, 54), Panel);
            playLabel = Btn(transport, "播放", 5, 4, 78, 46, Toggle, Jade);
            Btn(transport, "归零", 89, 4, 72, 46, () => Seek(0));
            Btn(transport, "上帧", 167, 4, 68, 46, () => Seek(age - Step));
            Btn(transport, "下帧", 241, 4, 68, 46, () => Seek(age + Step));
            Btn(transport, F(speed) + "×", 315, 4, 72, 46, () => { speed = speed >= 2 ? .25f : speed * 2; Build(); });
            Btn(transport, loop ? "循环" : "单次", 393, 4, 74, 46, () => { loop = !loop; Build(); });
            clock = Label(Box(transport, "Time", 472, 0, Tactics ? 148 : 193, 54), "", 20, Gold);
            if (Tactics)
            {
                Btn(transport, "演出时长", 625, 4, 98, 46, () => Number("时长  0.25 – 30 秒", Score.duration, f => Score.duration = f));
                Btn(transport, "完整预演", 729, 4, 113, 46, ReplayPerformance, Gold);
            }
            else Btn(transport, Actions[action] + "  ·  " + TypeName(Unit.type), 674, 4, 168, 46, Library);
            if (Tactics) Timeline();
            else FrameStrip();
            Paint(Box(body, "Properties", 874, 82, 392, 638), Panel);
            Inspector();
            UpdateClock();
        }

        void Dismiss() { Delete(modal); modal = null; ReleaseAtlas(); }

        RectTransform Modal(string title, int height)
        {
            Dismiss();
            modal = Paint(Fill(transform, "Modal"), new Color(0, .02f, .04f, .84f), true);
            var safe = Fill(modal, "Safe");
            EditorMobileLayout.Install(safe, new Vector2(1280, 768));
            var box = Paint(Box(safe, "Dialog", 0, 46, 720, height), Panel);
            box.anchorMin = box.anchorMax = box.pivot = new Vector2(.5f, 1);
            Label(Box(box, "Title", 22, 10, 554, 58), title, 23, Gold, TextAnchor.MiddleLeft);
            Btn(box, "取消", 584, 10, 116, 56, Dismiss);
            return box;
        }

        void InputBox(string title, string value, Action<string> done)
        {
            var box = Modal(title, 176);
            var area = Paint(Box(box, "Input", 22, 84, 532, 66), Ink, true);
            var input = area.gameObject.AddComponent<InputField>();
            input.targetGraphic = area.GetComponent<Image>();
            input.textComponent = Label(Box(area, "Value", 10, 0, 512, 66), "", 23, Paper, TextAnchor.MiddleLeft);
            input.textComponent.resizeTextForBestFit = false;
            input.text = value;
            input.selectionColor = new Color(.2f, .7f, .6f, .45f);
            Btn(box, "确定", 566, 84, 134, 66, () => { string s = input.text.Trim(); Dismiss(); done(s); }, Jade);
            input.ActivateInputField();
        }

        void Number(string title, float value, Action<float> done) =>
            InputBox(title, F(value), s => Change(() => done(float.Parse(s, NumberStyles.Float, Invariant))));

        void Pick(string title, string[] items, Action<int> done, int start = 0, Action<int> audition = null)
        {
            const int size = 18;
            int pages = Mathf.Max(1, (items.Length + size - 1) / size);
            var box = Modal(title + $"    {start + 1} / {pages}", 630);
            for (int i = 0; i < size && i + start * size < items.Length; i++)
            {
                int ix = i + start * size;
                int x = 20 + (i % 2) * 344, y = 80 + i / 2 * 52;
                Btn(box, items[ix], x, y, audition == null ? 336 : 256, 46, () => { Dismiss(); done(ix); });
                if (audition != null) Btn(box, "试听", x + 260, y, 76, 46, () => audition(ix), Jade);
            }
            if (start > 0) Btn(box, "上一页", 20, 558, 334, 54, () => Pick(title, items, done, start - 1, audition));
            if (start + 1 < pages) Btn(box, "下一页", 364, 558, 336, 54, () => Pick(title, items, done, start + 1, audition));
        }

        void Audition(int id, bool original)
        {
            Require(IsSound(id, original), $"音效 {id} 不可用");
            playing = false;
            PlaySound(id, original);
        }

        void PickSound(BattleCue cue, bool original)
        {
            var media = GameMedia.Instance.MediaData;
            var skills = common.Skills.objects.Values.Where(s => s.kind == 2 && s.actionSound > 0)
                .OrderBy(s => s.Id).ToLookup(s => s.actionSound, s => s.Name);
            var ids = original ? Enumerable.Range(0, 200).Where(id => IsSound(id, true)).ToArray()
                : media.Keys.Where(IsSound).OrderByDescending(skills.Contains).ThenBy(id => id).ToArray();
            Require(ids.Length > 0, "音效库尚未加载或没有可用音效");
            var names = ids.Select(id => original ? $"SE {id:D3}"
                : $"{id}   {skills[id].FirstOrDefault() ?? IO.Path.GetFileName(media[id].res)}").ToArray();
            Pick(original ? "原生 SE · 点编号选用" : "游戏音效 · 点名称选用", names, i => Change(() =>
            {
                cue.originalSound = original;
                cue.sound = ids[i];
            }), audition: i => Audition(ids[i], original));
        }

        void Inspector()
        {
            Delete(inspector);
            inspector = Box(body, "Inspector", 880, 88, Width, 626);
            row = 0;
            if (Tactics)
            {
                Pair("战法参数", () => { rules = true; Inspector(); }, "战法表演器", () => { rules = false; Inspector(); }, rules ? 0 : 1);
                if (rules) SkillFields(); else ClipFields();
            }
            else UnitFields();
        }

        void Pair(string a, Action first, string b, Action second, int active = -1)
        {
            Btn(inspector, a, 0, row, 187, 46, first, active == 0 ? Jade : null);
            Btn(inspector, b, 193, row, 187, 46, second, active == 1 ? Jade : null);
            row += 52;
        }

        void Field(string name, string value, Action click)
        {
            Label(Box(inspector, name, 7, row, 146, 46), name, 19, Muted, TextAnchor.MiddleLeft);
            Btn(inspector, value, 155, row, 225, 46, click);
            row += 52;
        }
        void Num(string label, float value, Action<float> set) => Field(label, F(value), () => Number(label, value, set));
        void Int(string label, int value, Action<int> set) => Field(label, value.ToString(), () =>
            InputBox(label, value.ToString(), v => Change(() => set(int.Parse(v, Invariant)))));
        void Tip(string message)
        {
            Label(Box(inspector, "Hint", 6, row, 366, 48), message, 17, Muted, TextAnchor.MiddleLeft);
            row += 52;
        }
        void FxFields(int key)
        {
            Pair(key >= 0 ? $"特效库  ·  {key}" : "选择特效", Effects, "编辑此特效", () => LaunchEffect(key));
            Field("特效编号", key < 0 ? "未绑定" : key.ToString(), () => InputBox("0–245 / 1000–1346 / 2000–2099", key.ToString(),
                s => LinkEffect(int.Parse(s, Invariant))));
        }

        void UnitFields()
        {
            Pair("2D 序列帧", () => Change(() => Unit.mesh = false, true), "3D 模型", () => Change(() => Unit.mesh = true, true), Unit.mesh ? 1 : 0);
            string[] tabs = { "素材", "阵形", "挂点" };
            for (int i = 0; i < tabs.Length; i++)
            {
                int index = i;
                Btn(inspector, tabs[i], i * 128, row, 124, 46, () => { page = index; Inspector(); }, i == page ? Gold : null);
            }
            row += 52;
            if (page == 1)
            {
                Int("人数  1–36", Unit.count, v =>
                {
                    Unit.count = v;
                    Unit.columns = Mathf.Min(Unit.columns, v);
                });
                Int("列数  1–9", Unit.columns, v => Unit.columns = v);
                Num("间距  0.5–12", Unit.spacing, v => Unit.spacing = v);
                Num("身高  0.5–18", Unit.height, v => Unit.height = v);
                Num("离地  -5–10", Unit.lift, v => Unit.lift = v);
                Num("朝向  ±180°", Unit.yaw, v => Unit.yaw = v);
                if (!Unit.mesh) Num("水平锚点  0–1", Unit.pivot, v => Unit.pivot = v);
                Tip("单格宽 20，阵形中心跨度上限 18。");
                return;
            }
            if (page == 2)
            {
                FxFields(Unit.effect);
                Field("触发动作", Actions[Unit.effectMotion], () => Pick("触发动作", Actions, i => Change(() => Unit.effectMotion = i)));
                Num("挂点高度", Unit.effectHeight, v => Unit.effectHeight = v);
                Num("特效比例", Unit.effectScale, v => Unit.effectScale = v);
                Pair("解除绑定", () => LinkEffect(-1), "播放此动作", () => SelectAction(Unit.effectMotion));
                Tip("按部队中心挂载，循环动作会重复播放。");
                return;
            }
            Field("兵模名称", Unit.name, () => InputBox("兵模名称", Unit.name, s => Change(() => Unit.name = s)));
            if (Unit.mesh)
            {
                Pair("导入 GLB", () => Browse(true), "替换贴图", () => Browse(false, true));
                Field("基础色", Unit.texture == null ? "模型自带" : "清除替换贴图", () => Change(() => Unit.texture = null, true));
                var model = actor?.Model;
                Tip(model == null ? "Blender 导出 glTF 2.0 二进制，关闭压缩。" : $"{model.Vertices} 顶点   /   {model.Parts} 分组   /   {model.Names.Count} 动作");
                if (model != null)
                {
                    string[] names = new[] { "静止姿势" }.Concat(model.Names).ToArray();
                    Field(Actions[action] + "动作", names[Motion.animation + 1], () => Pick("选择模型动作", names, i => Change(() => Motion.animation = i - 1)));
                }
            }
            else
            {
                Pair("导入序列帧", () => Browse(), "追加图片", () => Browse(append: true));
                Pair("读取文件夹", () =>
                {
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
                    Folder(WindowDialog.OpenFolderDialog("导入序列帧目录"));
#else
                    InputBox("序列帧文件夹路径", "", s => Folder(s));
#endif
                }, "清空此动作", () => Change(() => { Motion.SetFrames(Array.Empty<string>(), null, false); frameIndex = 0; }, true));
                Field("导入图集", "行列切帧与预览", () => Browse(atlas: true));
                Int("帧率  1–60", Motion.fps, v => Motion.fps = v);
                Field("方向数", Motion.directions.ToString(), () => Pick("按方向分组，每组帧数相同", new[] { "单向", "六向", "八向" },
                    i => Change(() => Motion.directions = new[] { 1, 6, 8 }[i])));
                Tip(Motion.frames.Length > 0 ? $"{Actions[action]}  ·  每个方向 {Motion.frames.Length / Motion.directions} 帧"
                    : action == 0 ? "先导入待机序列帧或 PNG / JPG 图集。"
                    : action == 4 ? "未配置远程帧，沿用近战帧。" : "此动作留空时使用待机帧。");
            }
            Field("动作结束", Motion.loop ? "循环" : "保持末帧", () => Change(() => Motion.loop = !Motion.loop));
        }

        void SkillFields()
        {
            Field("名称", Skill.name, () => InputBox("战法名称", Skill.name, s => Change(() => Skill.name = s)));
            Field(Skill.created ? "绑定兵种" : "预览兵种", TypeName(Skill.troop), () => ChooseType(k => Change(() => Skill.troop = k, true)));
            Int("攻击  0–999", Skill.atk, v => Skill.atk = v);
            Int("攻城  0–999", Skill.siege, v => Skill.siege = v);
            Int("气力  0–100", Skill.energy, v => Skill.energy = v);
            Int("成功率  %", Skill.chance, v => Skill.chance = v);
            Int("所需适性  0–5", Skill.level, v => Skill.level = v);
            string range = string.Join(",", Skill.ranges);
            Field("射程  1–10", range, () => InputBox("可释放距离，逗号分隔", range,
                s => Change(() => Skill.ranges = s.Split(',', '，').Select(int.Parse).OrderBy(n => n).ToArray())));
            Pair(Skill.vsTroops ? "部队  ✓" : "部队  ×", () => Change(() => Skill.vsTroops = !Skill.vsTroops),
                Skill.vsBuildings ? "建筑  ✓" : "建筑  ×", () => Change(() => Skill.vsBuildings = !Skill.vsBuildings));
            Field("攻击方式", Skill.ranged ? "远程" : "近战", () => Change(() =>
            {
                Skill.ranged = !Skill.ranged;
                var attacks = Score.cues.Where(c => c.kind == CueKind.Caster && c.motion is 2 or 4).ToArray();
                if (attacks.Length == 1) attacks[0].motion = Skill.ranged ? 4 : 2;
            }));
            Tip(Skill.created ? "保存后为绑定兵种追加该战法。" : "保留原战法的位移、范围效果与兵种关联。");
        }

        void ClipFields()
        {
            var hit = Score.cues.Single(clip => clip.kind == CueKind.Hit);
            Pair("对手  " + TypeName(opponent), () => ChooseType(k => { opponent = k; ReloadStage(); Inspector(); }),
                $"片段列表  {Score.cues.Count}", () =>
                {
                    var ordered = Score.cues.OrderBy(clip => clip.time).ToArray();
                    Pick("按时间选择片段", ordered.Select(clip => $"{F(clip.time)}s   {Lanes[(int)clip.kind]}   {CueTitle(clip)}").ToArray(), i =>
                    {
                        selection = Score.cues.IndexOf(ordered[i]);
                        Seek(ordered[i].time);
                        Build();
                    });
                });
            var c = Selected;
            if (c == null)
            {
                Tip("点刻度定位，点 ＋ 添加片段。拖动片段可移动，拖动右边缘可调整时长。");
                Tip("点特效或音效片段，从资源库选用素材。");
                Pair($"命中  {F(hit.time)} 秒", () =>
                {
                    selection = Score.cues.IndexOf(hit);
                    Seek(hit.time);
                    Build();
                }, $"结算  {F(Duration)} 秒", () => Seek(Duration));
                Tip("用命中点对齐受击、特效和音效。演出结束后，实战统一结算。");
                Tip("「完整预演」从头播放一次，模拟命中和结算，不影响战局。");
                return;
            }
            Tip(c.kind == CueKind.Hit ? "命中表现" : Lanes[(int)c.kind] + "    /    " + CueTitle(c));
            Num("开始  秒", c.time, v => c.time = v);
            if (!c.Point) Num("时长  秒", c.length, v => c.length = v);
            switch (c.kind)
            {
                case CueKind.Caster:
                case CueKind.Target:
                    Field("动作", Actions[c.motion], () => Pick("选择动作", Actions, i => Change(() => c.motion = i)));
                    Num("突进比例  ±1", c.advance, v => c.advance = v);
                    Num("抬升  -5–20", c.rise, v => c.rise = v);
                    break;
                case CueKind.Effect:
                    FxFields(c.effect);
                    Field("挂点", Anchors[c.anchor], () => Pick("特效挂点", Anchors, i => Change(() => c.anchor = i)));
                    Num("高度  -5–20", c.rise, v => c.rise = v);
                    Num("特效比例", c.scale, v => c.scale = v);
                    break;
                case CueKind.Sound:
                    Pair("游戏音效库", () => PickSound(c, false), "原生 SE 库", () => PickSound(c, true), c.originalSound ? 1 : 0);
                    Int(c.originalSound ? "原生 SE 编号" : "游戏音效编号", c.sound, v =>
                    {
                        Require(IsSound(v, c.originalSound), $"音效 {v} 不可用");
                        c.sound = v;
                    });
                    Field("当前音效", "试听", () => Audition(c.sound, c.originalSound));
                    Tip("两套编号各自独立。可在库中逐条试听，点选素材后切换音效。");
                    break;
                case CueKind.Caption:
                    Field("字幕", c.text, () => InputBox("字幕（最多 40 字）", c.text, s => Change(() => c.text = s)));
                    break;
                case CueKind.Shake: Num("震幅  0.01–3", c.intensity, v => c.intensity = v); break;
                case CueKind.Hit:
                    Field("命中提示", string.IsNullOrEmpty(c.hitText) ? "已隐藏" : c.hitText, () =>
                        InputBox("命中提示（最多 16 字，留空隐藏）", c.hitText ?? "", s => Change(() => c.hitText = s)));
                    Tip("命中提示最多显示 0.45 秒，可与字幕同时显示。");
                    Tip("每场演出只有一个命中点。选中其他片段后，点「对齐命中」可将它移到这里。");
                    Tip($"实战在 {F(Duration)} 秒演出结束后结算伤害、位移与附加效果。预演不改动战局。");
                    return;
            }
            Field($"命中  {F(hit.time)} 秒", "对齐命中", () =>
            {
                Require(c.Point || hit.time + c.length <= Duration + .0001f, "对齐后片段超出演出，请先调整时长。");
                Change(() => c.time = hit.time);
                Seek(hit.time);
            });
            Pair("复制到游标", () => Insert(c.Copy()), "删除片段", () => Change(() => { Score.cues.Remove(c); selection = -1; }));
        }
    }
}
