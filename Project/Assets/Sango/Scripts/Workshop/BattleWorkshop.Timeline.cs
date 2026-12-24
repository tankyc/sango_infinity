using System;
using System.Linq;
using Sango.Workshop;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Sango.UI
{
    public sealed partial class BattleWorkshop
    {
        float Step => Tactics || Unit.mesh ? 1f / 30 : 1f / Motion.fps;
        Text frameCounter;
        readonly System.Collections.Generic.List<Image> thumbnails = new();
        int thumbnailStep;
        float clockAge = -1;
        int displayedFrame = -1;
        static float X(RectTransform track, PointerEventData e)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(track, e.position, e.pressEventCamera, out var local);
            return local.x;
        }

        void UpdateClock()
        {
            playLabel.text = playing ? "暂停" : "播放";
            if (clockAge == age) return;
            clockAge = age;
            // Avoid boxing both values each tick. Only the final UI text needs a string.
            Span<char> buffer = stackalloc char[32];
            age.TryFormat(buffer, out int elapsed, "F2", Invariant);
            "  /  ".AsSpan().CopyTo(buffer.Slice(elapsed));
            int at = elapsed + 5;
            Duration.TryFormat(buffer.Slice(at), out int length, "F2", Invariant);
            " s".AsSpan().CopyTo(buffer.Slice(at + length));
            clock.text = new string(buffer.Slice(0, at + length + 2));
            playhead.anchoredPosition = new Vector2(Mathf.Clamp01(age / Duration) * Track, 0);
            if (!Tactics && !Unit.mesh && frameCounter && Motion.frames.Length > 0)
            {
                int n = Motion.frames.Length / Motion.directions;
                frameIndex = Mathf.Min((int)(age * Motion.fps + .0001f), n - 1);
                if (displayedFrame == frameIndex) return;
                displayedFrame = frameIndex;
                frameCounter.text = $"{frameIndex + 1} / {n}";
                for (int i = 0; i < thumbnails.Count; i++)
                    thumbnails[i].color = i == frameIndex / thumbnailStep ? Gold : Tile;
            }
        }

        void Seek(float seconds)
        {
            playing = false;
            age = Mathf.Clamp(seconds, 0, Duration);
            UpdateClock();
        }

        void Ruler(RectTransform panel, int height)
        {
            ruler = Paint(Box(panel, "Ruler", 88, 0, Track, height), Ink, true);
            var drag = ruler.gameObject.AddComponent<UiDesignPointer>();
            drag.down = drag.move = e => Seek(X(ruler, e) / Track * Duration);
            for (int i = 0; i <= 10; ++i)
            {
                float x = i * Track / 10;
                Paint(Box(ruler, "Tick", x, 27, 1, height - 27), Tile);
                if (i < 10) Label(Box(ruler, "Second", x + 2, 0, 68, 26), F(i * Duration / 10), 15, Muted, TextAnchor.MiddleLeft);
            }
        }

        void Head(int height)
        {
            playhead = Paint(Box(ruler, "Playhead", 0, 0, 2, height), Paper);
            Paint(Box(playhead, "Handle", -4, 0, 10, 9), Gold);
        }

        void SelectAction(int i)
        {
            action = i;
            age = frameIndex = 0;
            playing = true;
            Build();
        }

        void FrameStrip()
        {
            thumbnails.Clear();
            frameCounter = null;
            var panel = Paint(Box(body, "Sequence", 14, 579, Left, 141), Panel);
            for (int i = 0; i < Actions.Length; ++i)
            {
                int index = i;
                Btn(panel, Actions[i], 6 + i * 103, 4, 97, 43, () => SelectAction(index), i == action ? Gold : null);
            }
            var frames = Motion.frames;
            int count = frames.Length / Motion.directions;
            frameIndex = Mathf.Clamp(frameIndex, 0, Mathf.Max(0, count - 1));
            if (!Unit.mesh && count > 0)
            {
                Btn(panel, "左移", 426, 4, 90, 43, () => MoveFrame(-1));
                Btn(panel, "右移", 522, 4, 90, 43, () => MoveFrame(1));
                Btn(panel, "删除帧", 618, 4, 94, 43, () => MoveFrame(0));
                frameCounter = Label(Box(panel, "Frame", 716, 4, 126, 43), "", 18, Jade);
            }
            var strip = Box(panel, "Frames", 0, 51, Left, 86);
            Label(Box(strip, "Action", 0, 23, 84, 62), Actions[action], 18, Muted);
            Ruler(strip, 84);
            if (!Unit.mesh && count > 0)
            {
                int step = thumbnailStep = Mathf.Max(1, Mathf.CeilToInt(count / 24f));
                for (int i = 0; i < count; i += step)
                {
                    float width = Track * Mathf.Min(step, count - i) / count;
                    var block = Paint(Box(ruler, "Frame", i * Track / count, 29, width - 2, 50),
                        frameIndex >= i && frameIndex < i + step ? Gold : Tile);
                    thumbnails.Add(block.GetComponent<Image>());
                    if (actor != null)
                    {
                        var image = Box(block, "Thumb", 2, 2, width - 6, 46).gameObject.AddComponent<RawImage>();
                        image.texture = actor.Texture(frames[i]);
                        image.raycastTarget = false;
                        var fit = image.gameObject.AddComponent<AspectRatioFitter>();
                        fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                        fit.aspectRatio = (float)image.texture.width / image.texture.height;
                    }
                }
                var drag = ruler.GetComponent<UiDesignPointer>();
                drag.down = drag.move = e =>
                {
                    frameIndex = Mathf.Clamp((int)(X(ruler, e) * count / Track), 0, count - 1);
                    Seek(frameIndex / (float)Motion.fps);
                };
            }
            else Label(Box(ruler, "Hint", 0, 27, Track, 50), Unit.mesh ? "拖动刻度查看模型动作" : "在素材页导入此动作的序列帧", 18, Muted);
            Head(84);
        }

        void MoveFrame(int delta)
        {
            int count = Motion.frames.Length / Motion.directions;
            int dest = frameIndex + delta;
            if (dest < 0 || dest >= count) return;
            Change(() =>
            {
                var frames = Motion.frames;
                if (delta == 0) Motion.frames = frames.Where((_, i) => i % count != frameIndex).ToArray();
                else for (int i = 0; i < frames.Length; i += count)
                    (frames[i + frameIndex], frames[i + dest]) = (frames[i + dest], frames[i + frameIndex]);
                frameIndex = dest;
                playing = false;
                age = frameIndex / (float)Motion.fps;
            }, delta == 0);
        }

        static string CueTitle(BattleCue c) => c.kind switch
        {
            CueKind.Caster or CueKind.Target => Actions[c.motion],
            CueKind.Effect => $"#{c.effect}  {Anchors[c.anchor]}",
            CueKind.Sound => $"♪ {c.sound}",
            CueKind.Caption => c.text,
            CueKind.Shake => $"震幅 {F(c.intensity)}",
            _ => "命中"
        };

        void Insert(BattleCue cue)
        {
            if (cue.kind == CueKind.Hit)
            {
                selection = Score.cues.FindIndex(c => c.kind == CueKind.Hit);
                Change(() => Selected.time = age);
                return;
            }
            Change(() =>
            {
                if (!cue.Point) cue.length = Mathf.Min(cue.length, Duration);
                cue.time = Mathf.Min(age, Duration - (cue.Point ? 0 : cue.length));
                selection = Score.cues.Count;
                Score.cues.Add(cue);
                rules = playing = false;
            });
        }

        void Timeline()
        {
            var panel = Paint(Box(body, "Timeline", 14, 388, Left, 332), Panel);
            Ruler(panel, 332);
            Label(Box(panel, "Unit", 0, 0, 88, 27), "秒", 15, Muted);
            for (int i = 0; i < Lanes.Length; i++)
            {
                int lane = i;
                Btn(panel, (i == 6 ? "移 " : "＋") + Lanes[i], 4, 29 + i * 43, 80, 39, () => Insert(new BattleCue
                    { kind = (CueKind)lane, motion = lane == 1 ? 3 : 2, effect = 36, length = Mathf.Min(.5f, Duration) }));
                Paint(Box(ruler, "Lane", 0, 29 + i * 43, Track, 39), new Color(1, 1, 1, .046f));
            }

            for (int i = 0; i < Score.cues.Count; ++i) if (i != selection) Clip(i);
            if (Selected != null) Clip(selection);
            Head(332);
        }

        void Clip(int index)
        {
            var cue = Score.cues[index];
            float width = cue.Point ? 60 : Mathf.Max(12, Track * cue.length / Duration);
            float Pos() => Mathf.Min(Track - width, Track * cue.time / Duration);
            bool active = selection == index;
            float y = 30 + (int)cue.kind * 43;
            var r = Paint(Box(ruler, cue.kind.ToString(), Pos(), y, width, 37),
                active ? Gold : cue.kind == CueKind.Hit ? Danger : cue.kind == CueKind.Effect ? Jade : new Color32(117, 172, 195, 255), true);
            var title = Fill(r, "Caption");
            if (!cue.Point && width > 26) title.offsetMax = new Vector2(-10, 0);
            Label(title, CueTitle(cue), 16, Ink);
            if (!cue.Point && width > 26) Paint(Box(r, "Trim", width - 8, 5, 3, 27), Ink);
            var pointer = r.gameObject.AddComponent<UiDesignPointer>();
            float start = 0, length = 0, origin = 0;
            bool trim = false;
            string before = null;
            pointer.down = e =>
            {
                selection = index;
                rules = playing = false;
                Seek(cue.time);
                Inspector();
                before = Snapshot();
                start = cue.time;
                length = cue.length;
                origin = X(ruler, e);
                trim = !cue.Point && X(r, e) > width - Mathf.Min(width * .33f, 14);
                r.GetComponent<Image>().color = Gold;
            };
            pointer.move = e =>
            {
                // The cue may change while the playhead stays at the same position.
                drawnAge = float.NaN;
                float delta = (X(ruler, e) - origin) * Duration / Track;
                if (trim)
                {
                    cue.length = Mathf.Clamp(Mathf.Round((length + delta) * 100) / 100, .05f, Duration - start);
                    width = Mathf.Max(12, Track * cue.length / Duration);
                    r.sizeDelta = new Vector2(width, 37);
                    if (r.Find("Trim") is RectTransform handle) handle.anchoredPosition = new Vector2(width - 8, -5);
                }
                else cue.time = Mathf.Clamp(Mathf.Round((start + delta) * 100) / 100, 0, Duration - (cue.Point ? 0 : length));
                r.anchoredPosition = new Vector2(Pos(), -y);
                Seek(trim ? cue.End : cue.time);
            };
            pointer.begin = e => e.eligibleForClick = false;
            pointer.end = _ => Safe(() =>
            {
                try { Score.Validate(); Remember(before); Build(); }
                catch { Restore(before); throw; }
            });
            var button = r.gameObject.AddComponent<Button>();
            button.onClick.AddListener(Build);
        }
    }
}
