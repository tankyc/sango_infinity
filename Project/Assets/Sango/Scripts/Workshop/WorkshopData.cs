using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Sango.Core;
using Sango.Core.San11;
using UnityEngine;
using IO = System.IO;

namespace Sango.Workshop
{
    internal static class WorkshopData
    {
        internal static string Root => IO.Path.Combine(Sango.Path.CustomEditRootPath ?? Application.persistentDataPath, "BattleWorkshop");
        internal static string UnitFile(int id) => IO.Path.Combine(Root, $"unit_{id}.json");
        internal static string SkillFile(int id) => IO.Path.Combine(Root, $"skill_{id}.json");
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

    [Serializable]
    internal sealed class UnitDesign
    {
        [Serializable]
        internal sealed class Motion
        {
            public string[] frames = Array.Empty<string>();
            public int fps = 12, directions = 1, animation = -1;
            public bool loop = true;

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
        public Motion[] motions = { new(), new(), new() { loop = false }, new() { loop = false } };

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
            WorkshopData.Range(effectMotion, 0, 3, "特效动作");
            WorkshopData.Require(effect == -1 || EffectLibrary.ValidKey(effect), "特效编号不存在");
            int rows = (count + columns - 1) / columns;
            WorkshopData.Require((Mathf.Max(columns, rows) - 1) * spacing <= 18, "阵形中心跨度超过 18，请减少间距或调整列数");
            WorkshopData.Require(motions?.Length == 4, "需要四个动作槽");
            int total = 0;
            foreach (var m in motions)
            {
                WorkshopData.Require(m?.frames != null && (m.directions == 1 || m.directions == 6 || m.directions == 8)
                    && m.frames.Length % m.directions == 0, "帧数必须能被方向数整除");
                WorkshopData.Range(m.fps, 1, 60, "帧率");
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
        public string text = "出击";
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
            WorkshopData.Range(motion, 0, 3, "动作");
            WorkshopData.Range(anchor, 0, 2, "挂点");
            WorkshopData.Range(advance, -1, 1, "突进比例");
            WorkshopData.Range(rise, -5, 20, "高度");
            WorkshopData.Range(scale, .001f, 2, "特效比例");
            WorkshopData.Range(intensity, .01f, 3, "震幅");
            if (kind == CueKind.Effect) WorkshopData.Require(EffectLibrary.ValidKey(effect), "特效编号不存在");
            if (kind == CueKind.Sound) WorkshopData.Range(sound, 1, 999999, "音效编号");
            if (kind == CueKind.Caption) WorkshopData.Require(!string.IsNullOrWhiteSpace(text) && text.Length <= 40, "字幕需为 1 至 40 字");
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
            new() { kind = CueKind.Hit, time = 1.2f }
        };

        internal void Validate()
        {
            WorkshopData.Range(duration, .25f, 30, "演出时长");
            WorkshopData.Require(cues != null && cues.Count <= 128 && cues.All(c => c != null), "最多 128 个片段");
            WorkshopData.Require(cues.Count(c => c.kind == CueKind.Hit) == 1, "必须有且仅有一个结算点");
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
        public int version = 1, id, troop = 2, atk = 25, siege, energy = 15, chance = 70, level = 1;
        public int[] ranges = { 1 };
        public bool enabled = true, created, vsTroops = true, vsBuildings, ranged;
        public string name = "新战法";
        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public BattleScore score = new();

        internal static BattleSkill From(Skill s, int type)
        {
            var d = new BattleSkill { id = s.Id, name = s.Name, troop = type, atk = s.atk, siege = s.atkDurability,
                energy = s.costEnergy, chance = s.successRate, level = s.needAblilityLevel, ranges = s.spellRanges?.ToArray() ?? new[] { 1 },
                vsTroops = s.canDamageTroop, vsBuildings = s.canDamageBuilding, ranged = s.isRange };
            d.score.cues[0].text = s.Name;
            if (s.actionSound > 0) d.score.cues[2].sound = s.actionSound;
            if (s.isRange) d.score.cues[1].advance = .1f;
            return d;
        }

        internal void Validate()
        {
            WorkshopData.Require(version == 1 && id > 0 && id <= 999999 && troop > 0 && score != null, "战法或兵种编号无效");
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
