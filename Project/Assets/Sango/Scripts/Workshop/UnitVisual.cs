using System;
using System.Collections.Generic;
using System.Linq;
using Sango.Core.San11;
using UnityEngine;
using UnityEngine.Rendering;
using static Sango.Workshop.WorkshopData;

namespace Sango.Workshop
{
    // Explicit timeline references select a saved design even when its global override is off.
    internal sealed class StageEffects : IDisposable
    {
        readonly Dictionary<int, EffectPlayback> effects = new();
        readonly Dictionary<int, uint> revisions = new();
        EffectLibrary bank;
        internal string Error { get; private set; }

        internal EffectPlayback Get(int key)
        {
            uint revision = EffectLibrary.Revision(key);
            if (effects.TryGetValue(key, out var loaded))
            {
                if (revisions[key] == revision) return loaded;
                loaded?.Dispose();
                loaded = null;
                Error = null;
            }
            revisions[key] = revision;
            try
            {
                bank ??= new EffectLibrary();
                var design = bank.Load(key);
                var layers = bank.Sources(key, design);
                if (design == null && key >= 2000) throw new InvalidOperationException("请先在特效编辑器保存作品");
                loaded = new EffectPlayback(bank, design ?? bank.Original(key, layers), layers);
            }
            catch (Exception ex)
            {
                Error = $"特效 {key} · {ex.Message}";
                Debug.LogWarning(Error);
            }
            return effects[key] = loaded;
        }

        public void Dispose()
        {
            foreach (var item in effects.Values) item?.Dispose();
            effects.Clear();
            revisions.Clear();
            Error = null;
            bank = null;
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
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            allocated.Add(tex);
            Require(tex.LoadImage(b, true) && tex.width == d.x && tex.height == d.y, "图片解码失败");
            return tex;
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
                        Texture2D first = null;
                        foreach (string key in m.frames)
                        {
                            if (!textures.TryGetValue(key, out var tex)) textures.Add(key, tex = Decode(Bytes(key, 16 << 20)));
                            tex.wrapMode = TextureWrapMode.Clamp;
                            if (!first) first = tex;
                            Require(first.width == tex.width && first.height == tex.height, "同一动作的序列帧尺寸需一致");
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
            var m = d.motions[action];
            count = Mathf.Clamp(Mathf.CeilToInt(d.count * strength), 1, d.count);
            rows = (count + d.columns - 1) / d.columns;
            var heading = direction * Quaternion.Euler(0, d.yaw, 0);
            right = direction * Vector3.right * (d.spacing * scale);
            forward = direction * Vector3.forward * (d.spacing * scale);
            drawLayer = layer;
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
                var tex = textures[m.frames[m.Index(time, angle)]];
                props.SetTexture("_MainTex", tex);
                props.SetFloat("_Flat", 1);
                props.SetColor("_Base", new Color(flash, flash, flash, 1));
                float aspect = (float)tex.width / tex.height;
                Submit(quad, Matrix4x4.TRS(Vector3.left * (aspect * d.pivot), Quaternion.identity, new Vector3(aspect, 1, 1)));
            }
            drawCamera = null;
            if (d.effect >= 0 && d.effectMotion == action)
            {
                var fx = effects.Get(d.effect);
                if (fx != null) fx.Draw(d.motions[action].loop ? time % fx.Design.Duration : time,
                    center + Vector3.up * (d.effectHeight * scale), heading, camera.transform.rotation,
                    d.effectScale * scale, null, default, null, camera, layer);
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
