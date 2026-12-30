using System;
using System.Collections.Generic;
using System.Linq;
using Sango.Core.San11;
using Sango.Render;
using UnityEngine;
using UnityEngine.Rendering;
using static Sango.Workshop.WorkshopData;

namespace Sango.Workshop
{
    // Explicit timeline references select a saved design even when its global override is off.
    internal sealed class StageEffects : IDisposable
    {
        internal sealed class Clip
        {
            internal readonly San11TroopEffect sampled;
            internal readonly EffectPlayback edit;
            internal float Duration => sampled ? sampled.duration : edit.Design.Duration;

            internal Clip(San11TroopEffect fx) => sampled = fx;
            internal Clip(EffectPlayback playback) => edit = playback;
        }

        readonly Dictionary<int, Clip> effects = new();
        readonly Dictionary<int, uint> revisions = new();
        EffectLibrary bank;
        readonly bool appliedOnly;
        internal StageEffects(bool appliedOnly = false) => this.appliedOnly = appliedOnly;
        San11TroopLibrary troops;
        TroopBatch alpha, add;
        internal string Error { get; private set; }

        // Keep only resources in the current draft. Decode them before the playhead
        // reaches the first frame of a new clip, including after a silent seek.
        internal void Prepare(BattleScore score)
        {
            var keys = new HashSet<int>();
            foreach (var cue in score.cues)
                if (cue.kind == CueKind.Effect) keys.Add(cue.effect);
            foreach (int key in effects.Keys.ToArray())
            {
                if (keys.Contains(key) && effects[key] != null) continue;
                effects[key]?.edit?.Dispose();
                effects.Remove(key);
                revisions.Remove(key);
            }
            Error = null;
            foreach (int key in keys)
            {
                var edit = Get(key)?.edit;
                if (edit == null) continue;
                // A peak can only occur when a clip starts. Reuse the same pool for
                // non-overlapping clips, including when the author jumps backwards.
                int peak = 0;
                foreach (var start in score.cues)
                {
                    if (start.kind != CueKind.Effect || start.effect != key) continue;
                    int count = 0;
                    foreach (var other in score.cues)
                        if (other.kind == CueKind.Effect && other.effect == key && other.Active(start.time)) count++;
                    peak = Math.Max(peak, count);
                }
                edit.PrepareWorld(peak);
            }
        }

        internal Clip Get(int key)
        {
            uint revision = EffectLibrary.Revision(key);
            if (effects.TryGetValue(key, out var loaded))
            {
                if (revisions[key] == revision) return loaded;
                loaded?.edit?.Dispose();
                loaded = null;
                Error = null;
            }
            revisions[key] = revision;
            try
            {
                bank ??= new EffectLibrary();
                var design = bank.Load(key);
                if (appliedOnly && design?.applied != true) design = null;
                // The map samples include each particle's animated right/up axes.
                // Only project to editable layers for an explicit design or a missing capture.
                if (design == null && key < 246)
                {
                    if (!troops) troops = Loader.ObjectLoader.LoadObject<San11TroopLibrary>(San11TroopLibrary.Path);
                    var fx = troops ? troops.Effect(key) : null;
                    if (fx && fx.frames && fx.starts?.Length > 1 && fx.duration > 0 &&
                        troops.quad && troops.alpha && troops.additive && troops.regions?.Length > 0)
                    {
                        alpha ??= new TroopBatch(512);
                        add ??= new TroopBatch(512);
                        return effects[key] = new Clip(fx);
                    }
                }
                var layers = bank.Sources(key, design);
                if (design == null && key >= 2000) throw new InvalidOperationException("请先在特效编辑器保存作品");
                loaded = new Clip(new EffectPlayback(bank, design ?? bank.Original(key, layers), layers));
            }
            catch (Exception ex)
            {
                Error = $"特效 {key} · {ex.Message}";
                Debug.LogWarning(Error);
            }
            return effects[key] = loaded;
        }

        internal void Draw(int key, float age, Vector3 position, Quaternion heading, float scale,
            Camera camera, int layer, bool loop = false)
        {
            var clip = Get(key);
            if (clip == null) return;
            if (loop) age %= clip.Duration;
            var facing = camera.transform.rotation;
            if (clip.edit != null)
            {
                clip.edit.Draw(age, position, heading, facing, scale, null, default, null, camera, layer);
                return;
            }
            clip.sampled.Append(alpha, add, position, heading, facing, age, scale, troops.regions);
            alpha.Flush(troops.quad, troops.alpha, camera, layer);
            add.Flush(troops.quad, troops.additive, camera, layer);
        }

        public void Dispose()
        {
            foreach (var item in effects.Values) item?.edit?.Dispose();
            effects.Clear();
            revisions.Clear();
            Error = null;
            bank = null;
            troops = null;
            alpha = add = null;
        }
    }

    internal sealed class UnitVisual : IDisposable
    {
        internal readonly UnitDesign Design;
        internal readonly BlenderModel Model;
        readonly Dictionary<string, Texture2D> textures = new();
        readonly List<Texture2D> allocated = new();
        readonly Material material;
        readonly Mesh quad;
        readonly MaterialPropertyBlock props = new();
        readonly Matrix4x4[] matrices = new Matrix4x4[36];
        readonly Action<Mesh, Matrix4x4> submit;
        readonly bool instanced;
        Camera drawCamera;
        int drawLayer, count, rows;
        Matrix4x4 origin;
        Vector3 right, forward;
        readonly StageEffects effects = new();
        internal string Error => effects.Error;
        internal Texture2D Texture(string key) => textures[key];
        internal void CheckFormation()
        {
            if (Model == null) return;
            Require(Model.Vertices * Design.count <= 500000 && Model.Parts * Design.count <= 144,
                "队列超过 50 万顶点或 144 个绘制分组，请降低人数");
            Require(Design.motions.All(m => m.animation < Model.Names.Count), "所选模型动作不存在");
        }
        long pixels, bytesRead;

        // Check compressed image dimensions before LoadImage allocates its output.
        internal static Vector2Int ImageSize(byte[] b)
        {
            int U16(int i) => b[i] * 256 + b[i + 1];
            if (b.Length >= 24 && BitConverter.ToUInt32(b, 0) == 0x474e5089 &&
                BitConverter.ToUInt32(b, 4) == 0x0a1a0a0d && BitConverter.ToUInt32(b, 12) == 0x52444849)
                return new Vector2Int((U16(16) << 16) | U16(18), (U16(20) << 16) | U16(22));
            if (b.Length >= 12 && U16(0) == 0xffd8)
            {
                int pos = 2;
                while (pos + 9 < b.Length && b[pos] == 255)
                {
                    int code = b[pos + 1], size = U16(pos + 2);
                    if (size < 2 || size > b.Length - pos - 2) break;
                    if (code == 0xc0 || code == 0xc1 || code == 0xc2)
                        return new Vector2Int(U16(pos + 7), U16(pos + 5));
                    pos += size + 2;
                }
            }
            throw new System.IO.InvalidDataException("请使用 PNG 或 JPG 图片");
        }

        Texture2D Decode(byte[] b)
        {
            var d = ImageSize(b);
            Range(d.x, 1, 4096, "贴图宽度");
            Range(d.y, 1, 4096, "贴图高度");
            pixels += (long)d.x * d.y;
            Require(pixels <= 32L << 20, "单兵模贴图合计不得超过 3200 万像素");
            var tex = LoadImage(b, d);
            allocated.Add(tex);
            return tex;
        }

        internal static Texture2D LoadImage(byte[] bytes, Vector2Int size)
        {
            Range(size.x, 1, 4096, "贴图宽度");
            Range(size.y, 1, 4096, "贴图高度");
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Require(tex.LoadImage(bytes, true) && tex.width == size.x && tex.height == size.y, "图片解码失败");
                return tex;
            }
            catch { San11Renderer.Free(tex); throw; }
        }

        internal UnitVisual(UnitDesign d, Dictionary<string, byte[]> imports = null)
        {
            Design = d;
            d.Validate(d.type);
            byte[] Bytes(string key, int limit)
            {
                byte[] b = imports != null && imports.TryGetValue(key, out var pending) ? pending : Read(Asset(key), limit);
                bytesRead += b.Length;
                Require(b.Length > 0 && b.Length <= limit && bytesRead <= 96L << 20, "单个兵模的素材合计最多 96 MB");
                return b;
            }

            try
            {
                var shader = Resources.Load<Shader>("WorkshopUnit");
                Require(shader, "缺少兵模着色器");
                instanced = SystemInfo.supportsInstancing;
                material = new Material(shader) { enableInstancing = instanced };
                submit = Submit;
                if (d.mesh)
                {
                    var external = d.texture != null ? Decode(Bytes(d.texture, 16 << 20)) : null;
                    Model = new BlenderModel(Bytes(d.model, 48 << 20), external, Decode);
                    CheckFormation();
                }
                else
                {
                    quad = new Mesh { name = "Workshop frames" };
                    quad.vertices = new[] { Vector3.zero, Vector3.right, new Vector3(1,1,0), Vector3.up };
                    quad.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
                    quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
                    foreach (var m in d.motions)
                    {
                        Vector2Int first = default;
                        for (int i = 0; i < m.frames.Length; ++i)
                        {
                            string key = m.frames[i];
                            if (!textures.TryGetValue(key, out var tex))
                            {
                                textures.Add(key, tex = Decode(Bytes(key, 16 << 20)));
                                tex.wrapMode = TextureWrapMode.Clamp;
                            }
                            var size = m.Region(i).Size(tex.width, tex.height);
                            if (i == 0) first = size;
                            Require(first == size, "同一动作的单帧尺寸需一致");
                        }
                    }
                }
            }
            catch { Dispose(); throw; }
        }

        // A formation shares one sampled pose, texture and material per part. Graphics copies
        // the matrices and property block on submission. Retain only scratch space between calls.
        void Submit(Mesh mesh, Matrix4x4 local)
        {
            var basis = origin * local;
            int columns = Design.columns;
            for (int row = 0, i = 0; row < rows; ++row)
            {
                int width = Mathf.Min(columns, count - i);
                var first = forward * ((rows - 1) * .5f - row);
                for (int col = 0; col < width; ++col, ++i)
                {
                    var offset = first + right * (col - (width - 1) * .5f);
                    var world = basis;
                    world.m03 += offset.x;
                    world.m13 += offset.y;
                    world.m23 += offset.z;
                    matrices[i] = world;
                }
            }
            if (instanced && count > 1)
                Graphics.DrawMeshInstanced(mesh, 0, material, matrices, count, props, ShadowCastingMode.Off,
                    false, drawLayer, drawCamera, LightProbeUsage.Off);
            else
                for (int i = 0; i < count; ++i)
                    Graphics.DrawMesh(mesh, matrices[i], material, drawLayer, drawCamera, 0, props, ShadowCastingMode.Off, false);
        }

        internal void Draw(Camera camera, int layer, Vector3 center, Quaternion direction, int action, float time,
            float scale = 1, float strength = 1, float flash = 1)
        {
            var d = Design;
            var m = d.Playback(action);
            count = Mathf.Clamp(Mathf.CeilToInt(d.count * strength), 1, d.count);
            rows = (count + d.columns - 1) / d.columns;
            var heading = direction * Quaternion.Euler(0, d.yaw, 0);
            right = direction * Vector3.right * (d.spacing * scale);
            forward = direction * Vector3.forward * (d.spacing * scale);
            drawLayer = MapLayers.TroopVisual(layer);
            drawCamera = camera;
            origin = Matrix4x4.TRS(center + direction * Vector3.up * (d.lift * scale),
                d.mesh ? heading : camera.transform.rotation, Vector3.one * (d.height * scale));

            props.Clear();
            if (Model != null) Model.Draw(m, time, props, submit);
            else
            {
                if (m.frames.Length == 0) m = d.motions[0];
                Vector3 view = camera.orthographic ? -camera.transform.forward : camera.transform.position - center;
                view.y = 0;
                float angle = Vector3.SignedAngle(heading * Vector3.forward, view, Vector3.up);
                int index = m.Index(time, angle);
                var tex = textures[m.frames[index]];
                var region = m.Region(index);
                var uv = region.UV(tex);
                props.SetVector("_FrameRect", new Vector4(uv.x, uv.y, uv.width, uv.height));
                props.SetTexture("_MainTex", tex);
                props.SetFloat("_Flat", 1);
                props.SetColor("_Base", new Color(flash, flash, flash, 1));
                float aspect = region.Whole ? (float)tex.width / tex.height : (float)region.width / region.height;
                Submit(quad, Matrix4x4.TRS(Vector3.left * (aspect * d.pivot), Quaternion.identity, new Vector3(aspect, 1, 1)));
            }
            drawCamera = null;
            if (d.effect >= 0 && d.effectMotion == action)
            {
                effects.Draw(d.effect, time, center + Vector3.up * (d.effectHeight * scale), heading,
                    d.effectScale * scale, camera, drawLayer, d.motions[action].loop);
            }
        }

        // Shared by all visible shells of a type. No imported asset is owned by a pooled GameObject.
        static readonly Dictionary<string, UnitVisual> cache = new();
        string cacheKey;
        int leases;

        internal static UnitVisual Acquire(int type)
        {
            string key = UnitFile(type);
            if (cache.TryGetValue(key, out var found)) { found.leases++; return found; }
            try
            {
                var d = Load<UnitDesign>(key);
                if (d == null || !d.enabled) return null;
                d.Validate(type);
                return cache[key] = new UnitVisual(d) { cacheKey = key, leases = 1 };
            }
            catch (Exception ex) { Debug.LogWarning($"兵种 {type} 使用默认模型 · {ex.Message}"); return null; }
        }

        public void Dispose()
        {
            if (cacheKey != null)
            {
                if (--leases > 0) return;
                cache.Remove(cacheKey);
            }
            foreach (var texture in allocated) San11Renderer.Free(texture);
            Model?.Dispose();
            San11Renderer.Free(quad);
            San11Renderer.Free(material);
            effects.Dispose();
        }
    }
}
