using System;
using System.Collections.Generic;
using System.Linq;
using Sango.Core.San11;
using Sango.Workshop;
using UnityEngine;
using UnityEngine.UI;
using static Sango.Workshop.WorkshopData;

namespace Sango.UI
{
    public sealed partial class BattleWorkshop
    {
        Texture2D atlasTexture;
        Action atlasTick;

        void ReleaseAtlas()
        {
            atlasTick = null;
            if (atlasTexture) San11Renderer.Free(atlasTexture);
            atlasTexture = null;
        }

        string ExistingAtlas(byte[] bytes)
        {
            foreach (var item in imports)
                if (item.Value.AsSpan().SequenceEqual(bytes)) return item.Key;

            // A reopened draft no longer has pending bytes. Compare only previously
            // sliced sources, in chunks, so reuse doesn't allocate a second image.
            byte[] buffer = null;
            foreach (string key in Unit.motions.Where(m => m.regions != null).SelectMany(m => m.frames).Distinct())
            {
                if (imports.ContainsKey(key)) continue;
                var file = new System.IO.FileInfo(Asset(key));
                if (!file.Exists || file.Length != bytes.Length) continue;
                using var input = file.OpenRead();
                buffer ??= new byte[32768];
                int offset = 0;
                while (offset < bytes.Length)
                {
                    int n = input.Read(buffer, 0, Math.Min(buffer.Length, bytes.Length - offset));
                    if (n == 0 || !buffer.AsSpan(0, n).SequenceEqual(bytes.AsSpan(offset, n))) break;
                    offset += n;
                }
                if (offset == bytes.Length) return key;
            }
            return null;
        }

        internal void ImportAtlas(byte[] bytes, AtlasGrid grid, int directions, int fps, bool append)
        {
            Require(action == 0 || Unit.motions[0].frames.Length > 0, "请先为待机动作导入图片");
            Require(bytes.Length <= 16 << 20, "单张图集最多 16 MB");
            var size = UnitVisual.ImageSize(bytes);
            var regions = grid.Slice(size.x, size.y, directions);
            Range(fps, 1, 60, "帧率");
            Require(!append || Motion.frames.Length == 0 || directions == Motion.directions, "追加时方向数需与当前动作一致");
            // Reuse the source when several actions are chosen from the same sheet.
            string key = ExistingAtlas(bytes);
            var pending = new Dictionary<string, byte[]>();
            if (key == null)
            {
                Require(imports.Values.Sum(b => (long)b.Length) + bytes.Length <= 192L << 20, "本次草稿已达 192 MB，请先保存并重开");
                key = Guid.NewGuid().ToString("N");
                pending.Add(key, bytes);
            }
            ApplyImport(pending, () =>
            {
                Motion.fps = fps;
                Motion.directions = directions;
                Motion.SetFrames(Enumerable.Repeat(key, regions.Length).ToArray(), regions, append);
            });
            Status($"已导入 {regions.Length} 帧  ·  {directions} 个方向  ·  单帧 {regions[0].width} × {regions[0].height}");
        }

        internal void ShowAtlas(string path)
        {
            Require(action == 0 || Unit.motions[0].frames.Length > 0, "请先为待机动作导入图片");
            byte[] bytes = Read(path, 16 << 20);
            var size = UnitVisual.ImageSize(bytes);
            var panel = Modal($"导入图集    {Actions[action]}    /    {size.x} × {size.y}", 656);
            playing = false;
            atlasTexture = UnitVisual.LoadImage(bytes, size);
            atlasTexture.wrapMode = TextureWrapMode.Clamp;
            var grid = new AtlasGrid();
            int directions = Motion.directions, fps = Motion.fps, last = -1;
            bool append = false;
            FrameRegion[] cuts = null;
            float started = 0;

            RawImage Preview(string name, int x, int width)
            {
                var parent = Paint(Box(panel, name, x, 76, width, 208), Ink);
                var image = Box(parent, "Image", 0, 0, width, 208).gameObject.AddComponent<RawImage>();
                image.texture = atlasTexture;
                image.raycastTarget = false;
                return image;
            }
            void Fit(RawImage image, int w, int h)
            {
                Vector2 area = ((RectTransform)image.transform.parent).sizeDelta;
                Vector2 fit = new Vector2(w, h) * Mathf.Min((area.x - 8) / w, (area.y - 8) / h);
                image.rectTransform.sizeDelta = fit;
                image.rectTransform.anchoredPosition = Vector2.Scale((area - fit) * .5f, new Vector2(1, -1));
            }
            var full = Preview("Atlas", 20, 416);
            Fit(full, size.x, size.y);
            var mark = Paint(Box(full.transform, "Cell", 0, 0, 0, 0), new Color(1, .8f, .35f, .32f));
            var frame = Preview("Sample", 444, 256);
            var info = Label(Box(panel, "Info", 20, 286, 680, 44), "", 18, Jade);

            void Tick()
            {
                if (cuts == null) return;
                int index = Mathf.FloorToInt((Time.unscaledTime - started) * fps) % cuts.Length;
                if (index == last) return;
                last = index;
                var cell = cuts[index];
                frame.uvRect = cell.UV(atlasTexture);
                var scale = full.rectTransform.sizeDelta.x / size.x;
                mark.anchoredPosition = new Vector2(cell.x, -cell.y) * scale;
                mark.sizeDelta = new Vector2(cell.width, cell.height) * scale;
            }
            void Error(string text)
            {
                info.text = text;
                info.color = Danger;
            }
            void Refresh()
            {
                try
                {
                    cuts = grid.Slice(size.x, size.y, directions);
                    Range(fps, 1, 60, "帧率");
                    Require(!append || Motion.frames.Length == 0 || Motion.directions == directions, "追加时方向数需与当前动作一致");
                    var cell = cuts[0];
                    info.text = $"单帧 {cell.width} × {cell.height}    /    {directions} 向 × {cuts.Length / directions} 帧    /    共 {cuts.Length} 帧";
                    info.color = Jade;
                    Fit(frame, cell.width, cell.height);
                    started = Time.unscaledTime;
                    last = -1;
                    Tick();
                }
                catch (System.IO.InvalidDataException ex) { cuts = null; Error(ex.Message); }
                mark.gameObject.SetActive(cuts != null);
                frame.enabled = cuts != null;
            }

            void NumberField(int index, string title, int value, Action<int> set)
            {
                int x = 20 + index % 4 * 172, y = 334 + index / 4 * 56;
                Label(Box(panel, title, x, y, 84, 48), title, 17, Muted, TextAnchor.MiddleLeft);
                var area = Paint(Box(panel, "Input" + index, x + 84, y, 78, 48), Ink, true);
                var field = area.gameObject.AddComponent<InputField>();
                field.targetGraphic = area.GetComponent<Image>();
                field.textComponent = Label(Box(area, "Value", 3, 0, 72, 48), "", 19);
                field.textComponent.resizeTextForBestFit = false;
                field.contentType = InputField.ContentType.IntegerNumber;
                field.characterLimit = 8;
                field.text = value.ToString();
                field.onValueChanged.AddListener(s => { set(int.TryParse(s, out int n) ? n : -1); Refresh(); });
            }
            NumberField(0, "列数", grid.columns, v => grid.columns = v);
            NumberField(1, "行数", grid.rows, v => grid.rows = v);
            NumberField(2, "起始格", grid.first, v => grid.first = v);
            NumberField(3, "帧数", grid.count, v => grid.count = v);
            NumberField(4, "左右边距", grid.marginX, v => grid.marginX = v);
            NumberField(5, "上下边距", grid.marginY, v => grid.marginY = v);
            NumberField(6, "列间距", grid.gapX, v => grid.gapX = v);
            NumberField(7, "行间距", grid.gapY, v => grid.gapY = v);
            NumberField(8, "帧率", fps, v => fps = v);
            void Option(int x, int y, Func<string> label, Action next)
            {
                Text text = null;
                text = Btn(panel, label(), x, y, 164, 48, () => { next(); text.text = label(); Refresh(); });
            }
            Option(192, 446, () => directions + " 个方向", () => directions = directions == 1 ? 6 : directions == 6 ? 8 : 1);
            Option(364, 446, () => grid.byColumn ? "逐列读取" : "逐行读取", () => grid.byColumn = !grid.byColumn);
            Option(536, 446, () => grid.reverse ? "各方向倒序" : "各方向正序", () => grid.reverse = !grid.reverse);
            Label(Box(panel, "Help", 20, 498, 680, 68), "从左上角第 1 格起算，帧数填 0 取到末格。边距与间距单位为像素。\n多方向按顺序等分，每个方向的帧需连续排列。", 17, Muted, TextAnchor.MiddleLeft);
            Option(20, 578, () => append ? "追加到动作" : "替换当前动作", () => append = !append);
            Btn(panel, "确认导入", 444, 572, 256, 60, () =>
            {
                if (cuts == null) return;
                try { ImportAtlas(bytes, grid, directions, fps, append); Dismiss(); }
                catch (Exception ex) { Error(ex.Message); }
            }, Jade);
            atlasTick = Tick;
            Refresh();
        }
    }
}
