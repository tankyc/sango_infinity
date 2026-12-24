using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Sango.Core;
using Sango.Core.San11;
using Sango.Render;
using UnityEngine;
using IO = System.IO;

namespace Sango.Workshop
{
    internal static class WorkshopData
    {
        internal static string Root => IO.Path.Combine(Sango.Path.CustomEditRootPath ?? Application.persistentDataPath, "BattleWorkshop");
        internal static string UnitFile(int id) => IO.Path.Combine(Root, $"unit_{id}.json");
        internal static string SkillFile(int id) => IO.Path.Combine(Root, $"skill_{id}.json");

        // GameMedia also contains music, dialogue and empty slots. Native SE numbers
        // have a separate namespace (including a valid 0).
        internal static bool IsSound(int id) => IsSound(id, false);
        internal static bool IsSound(int id, bool original)
        {
            if (original) return San11Sound.Resource(id) != null;
            if (id <= 0 || id is >= 9 and <= 13 or >= 2244 and <= 2248) return false;
            if (!GameMedia.Instance.MediaData.TryGetValue(id, out var media) || string.IsNullOrWhiteSpace(media?.res))
                return false;
            string path = media.res.Replace('\\', '/');
            return IO.Path.HasExtension(path) && (id <= 114 ||
                path.IndexOf("/SFX/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                path.IndexOf("/SE_", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        internal static void PlaySound(int id, bool original)
        {
            if (!IsSound(id, original)) return;
            if (original) San11Sound.Play(id);
            else GameMedia.Instance.PlaySfx(id);
        }

        internal static string Asset(string key)
        {
            Require(key?.Length == 32 && Guid.TryParseExact(key, "N", out _), "素材编号无效");
            return IO.Path.Combine(Root, "Assets", key);
        }

        internal static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidDataException(message);
        }

        internal static void Range(float value, float min, float max, string name)
        {
            if (!(value >= min && value <= max)) throw new InvalidDataException($"{name} 需在 {min} 至 {max} 之间");
        }

        internal static byte[] Read(string file, int max)
        {
            using var input = IO.File.OpenRead(file);
            Require(input.Length > 0 && input.Length <= max, $"文件为空或过大 · {IO.Path.GetFileName(file)}");
            var bytes = new byte[(int)input.Length];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int n = input.Read(bytes, offset, bytes.Length - offset);
                if (n == 0) throw new EndOfStreamException();
                offset += n;
            }
            return bytes;
        }

        internal static T Load<T>(string file) where T : class =>
            !IO.File.Exists(file) ? null : JsonConvert.DeserializeObject<T>(System.Text.Encoding.UTF8.GetString(Read(file, 512 << 10)))
                ?? throw new InvalidDataException("作品文件无效");

        internal static void Write(string path, byte[] bytes, bool backup = false, bool createOnly = false)
        {
            IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(path));
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                IO.File.WriteAllBytes(tmp, bytes);
                if (!createOnly && IO.File.Exists(path))
                    IO.File.Replace(tmp, path, backup ? path + "." + Guid.NewGuid().ToString("N") + ".bak" : null);
                else IO.File.Move(tmp, path);
            }
            finally { if (IO.File.Exists(tmp)) IO.File.Delete(tmp); }
        }

        internal static void Save(string path, object value, bool backup = false) =>
            Write(path, System.Text.Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(value, Formatting.Indented)), backup);

        // Same precedence as other CustomEdit data. Never write the base tables or a mod.
        internal static void Apply(ScenarioCommonData common)
        {
            if (string.IsNullOrEmpty(Sango.Path.CustomEditRootPath) || !IO.Directory.Exists(Root)) return;
            foreach (string file in IO.Directory.GetFiles(Root, "skill_*.json").OrderBy(p => p, StringComparer.Ordinal))
            {
                try
                {
                    var draft = Load<BattleSkill>(file);
                    if (draft == null || !draft.enabled) continue;
                    Require(file == SkillFile(draft.id), "战法文件名与编号不符");
                    draft.Apply(common);
                }
                catch (Exception ex) { Debug.LogWarning($"跳过战法 {IO.Path.GetFileName(file)} · {ex.Message}"); }
            }
        }

        // Compare digit runs without converting arbitrarily long file names to integers.
        internal static int NaturalOrder(string a, string b)
        {
            string x = IO.Path.GetFileName(a), y = IO.Path.GetFileName(b);
            int i = 0, j = 0;
            while (i < x.Length && j < y.Length)
            {
                if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
                {
                    int p = i, q = j;
                    while (i < x.Length && char.IsDigit(x[i])) i++;
                    while (j < y.Length && char.IsDigit(y[j])) j++;
                    while (p < i && x[p] == '0') p++;
                    while (q < j && y[q] == '0') q++;
                    int n = (i - p).CompareTo(j - q);
                    if (n != 0) return n;
                    n = string.CompareOrdinal(x, p, y, q, i - p);
                    if (n != 0) return n;
                    continue;
                }
                int c = char.ToUpperInvariant(x[i++]).CompareTo(char.ToUpperInvariant(y[j++]));
                if (c != 0) return c;
            }
            int left = (x.Length - i).CompareTo(y.Length - j);
            return left != 0 ? left : string.CompareOrdinal(a, b);
        }
    }

    // Coordinates are in source pixels from the top left. All zero means a standalone image.
    [Serializable]
    internal struct FrameRegion
    {
        public int x, y, width, height;
        internal bool Whole => x == 0 && y == 0 && width == 0 && height == 0;

        internal Vector2Int Size(int w, int h)
        {
            if (Whole) return new Vector2Int(w, h);
            WorkshopData.Require(width > 0 && height > 0 && x >= 0 && y >= 0 && x <= w - width && y <= h - height,
                "图集切片超出图片边界");
            return new Vector2Int(width, height);
        }

        internal Rect UV(Texture tex)
        {
            if (Whole) return new Rect(0, 0, 1, 1);
            // Sample between pixel centres to keep bilinear filtering inside the cell.
            return new Rect((x + .5f) / tex.width, (tex.height - y - height + .5f) / tex.height,
                (width - 1f) / tex.width, (height - 1f) / tex.height);
        }
    }

    internal sealed class AtlasGrid
    {
        public int columns = 1, rows = 1, first = 1, count, marginX, marginY, gapX, gapY;
        public bool byColumn, reverse;

        internal FrameRegion[] Slice(int width, int height, int directions)
        {
            WorkshopData.Range(columns, 1, 4096, "列数");
            WorkshopData.Range(rows, 1, 4096, "行数");
            WorkshopData.Range(marginX, 0, 4096, "左右边距");
            WorkshopData.Range(marginY, 0, 4096, "上下边距");
            WorkshopData.Range(gapX, 0, 4096, "列间距");
            WorkshopData.Range(gapY, 0, 4096, "行间距");
            int w = width - marginX * 2 - gapX * (columns - 1);
            int h = height - marginY * 2 - gapY * (rows - 1);
            WorkshopData.Require(w > 0 && h > 0 && w % columns == 0 && h % rows == 0, "扣除边距和间距后，图片需能按行列整分");
            w /= columns;
            h /= rows;
            int cells = columns * rows;
            WorkshopData.Require(first >= 1 && first <= cells, "起始格超出图集范围");
            int n = count == 0 ? cells - first + 1 : count;
            WorkshopData.Require(n > 0 && n <= 512 && n <= cells - first + 1, "帧数超出图集范围或超过 512 帧");
            WorkshopData.Require((directions is 1 or 6 or 8) && n % directions == 0, "所选帧数需能被方向数整除");
            var regions = new FrameRegion[n];
            int group = n / directions;
            for (int i = 0; i < n; i++)
            {
                int cell = first - 1 + (reverse ? i / group * group + group - 1 - i % group : i);
                int col = byColumn ? cell / rows : cell % columns;
                int row = byColumn ? cell % rows : cell / columns;
                regions[i] = new FrameRegion { x = marginX + col * (w + gapX), y = marginY + row * (h + gapY), width = w, height = h };
            }
            return regions;
        }
    }

    [Serializable]
    internal sealed class UnitDesign
    {
        [Serializable]
        internal sealed class Motion
        {
            public string[] frames = Array.Empty<string>();
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
            public FrameRegion[] regions;
            public int fps = 12, directions = 1, animation = -1;
            public bool loop = true;
            internal float Duration => frames.Length == 0 ? 2f : (float)frames.Length / directions / fps;
            internal FrameRegion Region(int i) => regions == null ? default : regions[i];

            internal void SetFrames(string[] keys, FrameRegion[] cuts, bool append)
            {
                WorkshopData.Require(cuts == null || cuts.Length == keys.Length, "图集切片与帧数不符");
                if (!append || frames.Length == 0)
                {
                    frames = keys;
                    regions = cuts;
                    return;
                }
                WorkshopData.Require(keys.Length % directions == 0, "追加帧数需能被方向数整除");
                // Append within each facing, keeping each direction's samples contiguous.
                var all = new string[frames.Length + keys.Length];
                var slices = regions == null && cuts == null ? null : new FrameRegion[all.Length];
                int a = frames.Length / directions, b = keys.Length / directions;
                for (int i = 0; i < directions; i++)
                {
                    int dest = i * (a + b);
                    Array.Copy(frames, i * a, all, dest, a);
                    Array.Copy(keys, i * b, all, dest + a, b);
                    if (regions != null) Array.Copy(regions, i * a, slices, dest, a);
                    if (cuts != null) Array.Copy(cuts, i * b, slices, dest + a, b);
                }
                frames = all;
                regions = slices;
            }

            internal int Index(float seconds, float degrees)
            {
                int count = frames.Length / directions;
                int face = Mathf.RoundToInt(Mathf.Repeat(degrees, 360) * directions / 360) % directions;
                // Match the frame strip when frame / fps rounds just below an integer.
                int frame = Mathf.FloorToInt(Mathf.Max(0, seconds) * fps + .0001f);
                return face * count + (loop ? frame % count : Mathf.Min(frame, count - 1));
            }
        }

        public int version = 1, type;
        public string name = "新兵模", model, texture;
        public bool enabled = true, mesh;
        public int count = 9, columns = 3, effect = -1, effectMotion = 2;
        public float height = 4, spacing = 3.2f, yaw, lift, pivot = .5f, effectScale = .05f, effectHeight = 2;
        // Keep v1 hit at index 3. Old four-slot designs use the original attack for both modes.
        public Motion[] motions = { new(), new(), new() { loop = false }, new() { loop = false }, new() { loop = false } };

        [System.Runtime.Serialization.OnDeserialized]
        void Upgrade(System.Runtime.Serialization.StreamingContext context)
        {
            if (version == 1 && motions?.Length == 4)
            {
                Array.Resize(ref motions, 5);
                motions[4] = new Motion { loop = false, animation = motions[2]?.animation ?? -1 };
            }
        }

        internal Motion Playback(int action) =>
            !mesh && action == 4 && motions[4].frames.Length == 0 ? motions[2] : motions[action];

        internal void Validate(int expected, bool requireAsset = true)
        {
            WorkshopData.Require(version == 1 && type == expected && type > 0 && type <= 999999, "兵种编号无效");
            WorkshopData.Require(!string.IsNullOrWhiteSpace(name) && name.Length <= 32, "兵模名称需为 1 至 32 字");
            WorkshopData.Range(count, 1, 36, "人数");
            WorkshopData.Range(columns, 1, Mathf.Min(9, count), "列数");
            WorkshopData.Range(height, .5f, 18, "高度");
            WorkshopData.Range(spacing, .5f, 12, "间距");
            WorkshopData.Range(yaw, -180, 180, "朝向");
            WorkshopData.Range(lift, -5, 10, "离地");
            WorkshopData.Range(pivot, 0, 1, "水平锚点");
            WorkshopData.Range(effectScale, .001f, 2, "特效比例");
            WorkshopData.Range(effectHeight, -5, 20, "挂点高度");
            WorkshopData.Range(effectMotion, 0, 4, "特效动作");
            WorkshopData.Require(effect == -1 || EffectLibrary.ValidKey(effect), "特效编号不存在");
            int rows = (count + columns - 1) / columns;
            WorkshopData.Require((Mathf.Max(columns, rows) - 1) * spacing <= 18, "阵形中心跨度超过 18，请减少间距或调整列数");
            WorkshopData.Require(motions?.Length == 5, "需要五个动作槽");
            int total = 0;
            foreach (var m in motions)
            {
                WorkshopData.Require(m?.frames != null && (m.directions == 1 || m.directions == 6 || m.directions == 8)
                    && m.frames.Length % m.directions == 0, "帧数必须能被方向数整除");
                WorkshopData.Range(m.fps, 1, 60, "帧率");
                WorkshopData.Require(m.regions == null || m.regions.Length == m.frames.Length, "图集切片与帧数不符");
                if (m.regions != null) foreach (var region in m.regions) region.Size(4096, 4096);
                WorkshopData.Range(m.animation, -1, 63, "模型动作");
                total += m.frames.Length;
                foreach (var key in m.frames) WorkshopData.Asset(key);
            }
            WorkshopData.Require(total <= 512, "所有动作合计最多 512 帧");
            if (model != null) WorkshopData.Asset(model);
            if (texture != null) WorkshopData.Asset(texture);
            if (requireAsset) WorkshopData.Require(mesh ? model != null : motions[0].frames.Length > 0,
                mesh ? "请导入 Blender 导出的 GLB 模型" : "请先导入待机序列帧");
        }

        internal void Save(Dictionary<string, byte[]> imports, bool backup = false)
        {
            Validate(type);
            var pending = new List<string>();
            foreach (string key in motions.SelectMany(m => m.frames).Concat(new[] { model, texture }).Where(k => k != null).Distinct())
            {
                string path = WorkshopData.Asset(key);
                if (IO.File.Exists(path)) continue;
                WorkshopData.Require(imports.TryGetValue(key, out var bytes) && bytes?.Length > 0, "缺少导入的素材");
                pending.Add(key);
            }
            // Only roll back files created by this save. Other drafts may reference older assets.
            var created = new List<string>(pending.Count);
            try
            {
                foreach (string key in pending)
                {
                    string path = WorkshopData.Asset(key);
                    WorkshopData.Write(path, imports[key], createOnly: true);
                    created.Add(path);
                }
                WorkshopData.Save(WorkshopData.UnitFile(type), this, backup);
            }
            catch
            {
                foreach (string path in created)
                {
                    try { IO.File.Delete(path); }
                    catch (Exception ex) { Debug.LogWarning($"清理未保存素材失败 · {ex.Message}"); }
                }
                throw;
            }
            foreach (string key in pending) imports.Remove(key);
        }
    }

    internal enum CueKind { Caster, Target, Effect, Sound, Caption, Shake, Hit }

    [Serializable]
    internal sealed class BattleCue
    {
        public CueKind kind;
        public float time, length = .5f, advance, rise, scale = .05f, intensity = .35f;
        public int motion = 2, anchor = 1, effect = 36, sound = 82;
        public bool originalSound;
        public string text = "出击";
        public string hitText = "命中";
        [JsonIgnore] internal bool Point => kind == CueKind.Hit || kind == CueKind.Sound;
        [JsonIgnore] internal float End => Point ? time : time + length;
        internal BattleCue Copy() => (BattleCue)MemberwiseClone();
        internal bool Active(float now) => now >= time && now < End;

        internal void Validate(float duration)
        {
            WorkshopData.Require(Enum.IsDefined(typeof(CueKind), kind), "未知轨道");
            WorkshopData.Range(time, 0, duration, "开始秒数");
            if (!Point) WorkshopData.Range(length, .05f, duration, "片段时长");
            WorkshopData.Require(End <= duration + .0001f, "片段超出演出时长");
            WorkshopData.Range(motion, 0, 4, "动作");
            WorkshopData.Range(anchor, 0, 2, "挂点");
            WorkshopData.Range(advance, -1, 1, "突进比例");
            WorkshopData.Range(rise, -5, 20, "高度");
            WorkshopData.Range(scale, .001f, 2, "特效比例");
            WorkshopData.Range(intensity, .01f, 3, "震幅");
            if (kind == CueKind.Effect) WorkshopData.Require(EffectLibrary.ValidKey(effect), "特效编号不存在");
            if (kind == CueKind.Sound)
            {
                if (originalSound) WorkshopData.Require(WorkshopData.IsSound(sound, true), "原生 SE 编号不存在");
                else WorkshopData.Range(sound, 1, 999999, "音效编号");
            }
            if (kind == CueKind.Caption) WorkshopData.Require(!string.IsNullOrWhiteSpace(text) && text.Length <= 40, "字幕需为 1 至 40 字");
            if (kind == CueKind.Hit) WorkshopData.Require(hitText == null || hitText.Length <= 16, "命中提示最多 16 字");
        }
    }

    [Serializable]
    internal sealed class BattleScore
    {
        public float duration = 2.5f;
        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<BattleCue> cues = new()
        {
            new() { kind = CueKind.Caption, text = "出击", length = .75f },
            new() { kind = CueKind.Caster, time = .25f, length = 1.8f, advance = .65f },
            new() { kind = CueKind.Sound, time = 1.1f },
            new() { kind = CueKind.Target, time = 1.2f, motion = 3, advance = -.15f },
            new() { kind = CueKind.Shake, time = 1.2f, length = .25f },
            new() { kind = CueKind.Hit, time = 1.2f },
            new() { kind = CueKind.Effect, time = 1.2f, length = .8f, scale = 1 }
        };

        internal void Validate()
        {
            WorkshopData.Range(duration, .25f, 30, "演出时长");
            WorkshopData.Require(cues != null && cues.Count <= 128 && cues.All(c => c != null), "最多 128 个片段");
            WorkshopData.Require(cues.Count(c => c.kind == CueKind.Hit) == 1, "演出必须有且仅有一个命中点");
            WorkshopData.Require(cues.Where(c => c.kind == CueKind.Effect).Select(c => c.effect).Distinct().Count() <= 8,
                "每场演出最多使用 8 种特效");
            foreach (var c in cues) c.Validate(duration);
            foreach (var lane in cues.GroupBy(c => c.kind))
            {
                if (lane.Key == CueKind.Effect || lane.Key == CueKind.Sound) continue;
                float end = 0;
                foreach (var c in lane.OrderBy(c => c.time))
                {
                    WorkshopData.Require(c.time >= end - .0001f, "同一动作、字幕或镜头轨道的片段不能重叠");
                    end = c.End;
                }
            }
        }
    }

    [Serializable]
    internal sealed class BattleSkill
    {
        public int version = 2, id, troop = 2, atk = 25, siege, energy = 15, chance = 70, level = 1;
        public int[] ranges = { 1 };
        public bool enabled = true, created, vsTroops = true, vsBuildings, ranged;
        public string name = "新战法";
        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public BattleScore score = new();

        [System.Runtime.Serialization.OnDeserialized]
        void Upgrade(System.Runtime.Serialization.StreamingContext context)
        {
            if (version != 1) return;
            version = 2;
            if (ranged && score?.cues != null)
                foreach (var cue in score.cues)
                    if (cue?.kind == CueKind.Caster && cue.motion == 2) cue.motion = 4;
        }

        internal static BattleSkill From(Skill s, int type)
        {
            var d = new BattleSkill { id = s.Id, name = s.Name, troop = type, atk = s.atk, siege = s.atkDurability,
                energy = s.costEnergy, chance = s.successRate, level = s.needAblilityLevel, ranges = s.spellRanges?.ToArray() ?? new[] { 1 },
                vsTroops = s.canDamageTroop, vsBuildings = s.canDamageBuilding, ranged = s.isRange };
            // A mod may supply a complete performer without a local workshop file.
            if (s.timelineData?["workshop"] is JObject existing)
            {
                d.score = existing.ToObject<BattleScore>();
                return d;
            }
            var cues = d.score.cues;
            cues.Single(c => c.kind == CueKind.Caption).text = s.Name;
            var sound = cues.Single(c => c.kind == CueKind.Sound);
            if (s.actionSound > 0) sound.sound = s.actionSound;
            var attack = cues.Single(c => c.kind == CueKind.Caster);
            if (s.isRange)
            {
                attack.motion = 4;
                attack.advance = .1f;
            }
            var library = Loader.ObjectLoader.LoadObject<San11TroopLibrary>(San11TroopLibrary.Path);
            var move = library ? library.moves?.FirstOrDefault(m => m != null && m.skill == s.Id) : null;
            if (move == null) return d;

            // Expand the catalog into editable clips. Each sound keeps its original
            // numbering scheme. Old, explicitly saved scores are never repopulated.
            attack.motion = move.motion == 3 ? 4 : 2;
            attack.advance = move.advance;
            sound.time = TroopCast.StrikeTime(move.action);
            cues.Add(new BattleCue { kind = CueKind.Effect, effect = 46, anchor = 0, length = .8f, scale = .6f });
            if (move.strike >= 0)
                cues.Add(new BattleCue { kind = CueKind.Effect, effect = move.strike, anchor = move.strike is 41 or 51 ? 0 : 1,
                    time = sound.time, length = .75f, scale = 1 });
            if (move.projectile >= 0)
            {
                var (launch, impact) = TroopCast.ProjectileSounds(move.projectile);
                if (s.actionSound <= 0) cues.Remove(sound);
                if (launch >= 0) cues.Add(new BattleCue { kind = CueKind.Sound, time = TroopCast.Launch, originalSound = true, sound = launch });
                if (impact >= 0) cues.Add(new BattleCue { kind = CueKind.Sound, time = TroopCast.Hit, originalSound = true, sound = impact });
                bool stone = move.projectile >= 5;
                cues.Add(new BattleCue { kind = CueKind.Effect, effect = stone ? 72 : 52 + move.projectile, anchor = 2,
                    time = TroopCast.Launch, length = TroopCast.Hit - TroopCast.Launch, rise = 3, scale = 1 });
                cues.First(c => c.kind == CueKind.Effect && c.anchor == 1).effect = stone ? 65 : 67;
            }
            return d;
        }

        internal void Validate()
        {
            WorkshopData.Require(version == 2 && id > 0 && id <= 999999 && troop > 0 && score != null, "战法或兵种编号无效");
            WorkshopData.Require(!string.IsNullOrWhiteSpace(name) && name.Length <= 32, "战法名称需为 1 至 32 字");
            WorkshopData.Range(atk, 0, 999, "攻击");
            WorkshopData.Range(siege, 0, 999, "攻城");
            WorkshopData.Range(energy, 0, 100, "气力");
            WorkshopData.Range(chance, 0, 100, "成功率");
            WorkshopData.Range(level, 0, 5, "适性");
            WorkshopData.Require(ranges != null && ranges.Length >= 1 && ranges.Length <= 10 && ranges.Distinct().Count() == ranges.Length
                && ranges.All(n => n >= 1 && n <= 10), "射程需为 1 至 10 的不重复整数");
            score.Validate();
        }

        internal void Apply(ScenarioCommonData common)
        {
            Validate();
            var s = common.Skills.Get(id);
            var type = common.TroopTypes.Get(troop);
            WorkshopData.Require(type != null, "未找到兵种");
            if (created)
            {
                WorkshopData.Require(s == null || s.timelineData?["workshop"] != null, "新战法编号冲突");
                s = new Skill { Id = id, kind = 2, successMethod = "CommonMethod", criticalMethod = "CommonMethod",
                    canDamageMachine = true, canDamageBoat = true, personSound = new[] { 2698, 2684 } };
            }
            WorkshopData.Require(s != null && s.kind == 2, "未找到战法");
            s.Name = name;
            s.atk = atk;
            s.atkDurability = siege;
            s.costEnergy = energy;
            s.successRate = chance;
            s.needAblilityLevel = level;
            s.spellRanges = ranges.ToArray();
            s.isRange = ranged;
            s.canDamageTroop = vsTroops;
            s.canDamageBuilding = vsBuildings;
            if (created) s.visualType = ranged ? "Range" : "Melee";
            s.timelineData = new JObject { ["workshop"] = JObject.FromObject(score) };
            common.Skills.Add(s);
            if (created && type.skills?.Contains(id) != true)
                type.skills = (type.skills ?? Array.Empty<int>()).Append(id).ToArray();
        }
    }
}
