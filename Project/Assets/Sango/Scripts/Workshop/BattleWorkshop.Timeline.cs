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
        float Step => Tactics || ShowingMap || Unit.mesh ? 1f / 30 : 1f / Motion.fps;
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
            if (Tactics) SeekPreview(age);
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
                if (i < 10) Label(Box(ruler, "Second", x + 2, 0, Tactics && i == 9 ? 36 : 68, 26),
                    F(i * Duration / 10), 15, Muted, TextAnchor.MiddleLeft);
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
                int index = ActionOrder[i];
                Btn(panel, Actions[index], 6 + i * 83, 4, 78, 43, () => SelectAction(index), index == action ? Gold : null);
            }
            var frames = Motion.frames;
            int count = frames.Length / Motion.directions;
            frameIndex = Mathf.Clamp(frameIndex, 0, Mathf.Max(0, count - 1));
            if (!Unit.mesh && !compare && count > 0)
            {
                Btn(panel, "左移", 426, 4, 90, 43, () => MoveFrame(-1));
                Btn(panel, "右移", 522, 4, 90, 43, () => MoveFrame(1));
                Btn(panel, "删除帧", 618, 4, 94, 43, () => MoveFrame(0));
                frameCounter = Label(Box(panel, "Frame", 716, 4, 126, 43), "", 18, Jade);
            }
            var strip = Box(panel, "Frames", 0, 51, Left, 86);
            Label(Box(strip, "Action", 0, 23, 84, 62), Actions[action], 18, Muted);
            Ruler(strip, 84);
            if (!Unit.mesh && !compare && count > 0)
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
                        var region = Motion.Region(i);
                        image.uvRect = region.UV(image.texture);
                        image.raycastTarget = false;
                        var fit = image.gameObject.AddComponent<AspectRatioFitter>();
                        fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                        var size = region.Size(image.texture.width, image.texture.height);
                        fit.aspectRatio = (float)size.x / size.y;
                    }
                }
                var drag = ruler.GetComponent<UiDesignPointer>();
                drag.down = drag.move = e =>
                {
                    frameIndex = Mathf.Clamp((int)(X(ruler, e) * count / Track), 0, count - 1);
                    Seek(frameIndex / (float)Motion.fps);
                };
            }
            else Label(Box(ruler, "Hint", 0, 27, Track, 50), ShowingMap ? "游戏兵模 · 拖动刻度查看动作"
                : Unit.mesh ? "拖动刻度查看模型动作" : "在素材页导入此动作的序列帧", 18, Muted);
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
                var cuts = Motion.regions;
                if (delta == 0)
                {
                    Motion.frames = frames.Where((_, i) => i % count != frameIndex).ToArray();
                    Motion.regions = cuts?.Where((_, i) => i % count != frameIndex).ToArray();
                }
                else for (int i = 0; i < frames.Length; i += count)
                {
                    (frames[i + frameIndex], frames[i + dest]) = (frames[i + dest], frames[i + frameIndex]);
                    if (cuts != null) (cuts[i + frameIndex], cuts[i + dest]) = (cuts[i + dest], cuts[i + frameIndex]);
                }
                frameIndex = dest;
                playing = false;
                age = frameIndex / (float)Motion.fps;
            }, delta == 0);
        }

        static string CueTitle(BattleCue c) => c.kind switch
        {
            CueKind.Caster or CueKind.Target => Actions[c.motion],
            CueKind.Effect => $"#{c.effect}  {Anchors[c.anchor]}",
            CueKind.Sound => c.originalSound ? $"SE {c.sound:D3}" : $"音 {c.sound}",
            CueKind.Caption => c.text,
            CueKind.Shake => $"震幅 {F(c.intensity)}",
            _ => "命中"
        };

        void Insert(BattleCue cue)
        {
            rules = playing = false;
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
            });
        }

        void Timeline()
        {
            var panel = Paint(Box(body, "Timeline", 14, 388, Left, 332), Panel);
            Ruler(panel, 332);
            Label(Box(panel, "Unit", 0, 0, 88, 27), "时间轴 · 秒", 15, Muted);
            for (int i = 0; i < Lanes.Length; i++)
            {
                int lane = i;
                Btn(panel, (i == (int)CueKind.Hit ? "移 " : "＋") + Lanes[i], 4, 29 + i * 43, 80, 39, () => Insert(new BattleCue
                    { kind = (CueKind)lane, motion = lane == 1 ? 3 : Skill.ranged ? 4 : 2, effect = 36, scale = 1, length = Mathf.Min(.5f, Duration) }));
                Paint(Box(ruler, "Lane", 0, 29 + i * 43, Track, 39), new Color(1, 1, 1, .046f));
            }

            // A strike and its impact commonly overlap. Keep both reachable without
            // shortening their real durations. Denser stacks remain in the clip list.
            var rows = new int[Score.cues.Count];
            foreach (var kind in new[] { CueKind.Effect, CueKind.Sound })
            {
                int top = -1;
                float right = 0;
                foreach (int i in Enumerable.Range(0, rows.Length).Where(i => Score.cues[i].kind == kind)
                             .OrderBy(i => Score.cues[i].time))
                {
                    var cue = Score.cues[i];
                    float width = ClipWidth(cue);
                    float x = Mathf.Min(Track - width, Track * cue.time / Duration);
                    if (top >= 0 && x < right)
                    {
                        rows[top] = 1;
                        rows[i] = 2;
                    }
                    else { top = i; right = x + width; }
                }
            }
            for (int i = 0; i < rows.Length; ++i) if (i != selection) Clip(i, rows[i]);
            if (Selected != null) Clip(selection, rows[selection]);
            Label(Box(ruler, "Settlement", Track - 36, 0, 34, 26), "结算", 15, Gold);
            Paint(Box(ruler, "End", Track - 2, 26, 2, 304), Gold);
            Head(332);
        }

        float ClipWidth(BattleCue cue) => cue.Point ? 60 : Mathf.Max(12, Track * cue.length / Duration);

        void Clip(int index, int row)
        {
            var cue = Score.cues[index];
            float width = ClipWidth(cue);
            float Pos() => Mathf.Min(Track - width, Track * cue.time / Duration);
            bool active = selection == index;
            float y = 30 + (int)cue.kind * 43 + (row == 2 ? 20 : 0);
            float height = row == 0 ? 37 : 17;
            var r = Paint(Box(ruler, cue.kind.ToString(), Pos(), y, width, height),
                active ? Gold : cue.kind == CueKind.Hit ? Danger : cue.kind == CueKind.Effect ? Jade : new Color32(117, 172, 195, 255), true);
            var title = Fill(r, "Caption");
            if (!cue.Point && width > 26) title.offsetMax = new Vector2(-10, 0);
            Label(title, CueTitle(cue), row == 0 ? 16 : 13, Ink);
            // The label stays within the track even for a sound at the very end.
            // Keep its trigger mark pinned to the actual time.
            RectTransform marker = null;
            float TriggerX() => Track * cue.time / Duration - Pos() - 2;
            if (cue.Point) marker = Paint(Box(r, "Trigger", TriggerX(), -2, 4, 9), Paper);
            if (!cue.Point && width > 26) Paint(Box(r, "Trim", width - 8, 5, 3, height - 10), Ink);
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
                    r.sizeDelta = new Vector2(width, height);
                    if (r.Find("Trim") is RectTransform handle) handle.anchoredPosition = new Vector2(width - 8, -5);
                }
                else cue.time = Mathf.Clamp(Mathf.Round((start + delta) * 100) / 100, 0, Duration - (cue.Point ? 0 : length));
                r.anchoredPosition = new Vector2(Pos(), -y);
                if (marker) marker.anchoredPosition = new Vector2(TriggerX(), 2);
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
