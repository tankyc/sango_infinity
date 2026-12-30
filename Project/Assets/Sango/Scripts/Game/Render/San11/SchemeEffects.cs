using System;
using System.Collections.Generic;
using Sango.Core.San11;
using Sango.Workshop;
using UnityEngine;
using Sample = Sango.Render.San11TroopEffect.Sample;
using EffectData = Sango.Core.San11.Data;

namespace Sango.Render
{
    // The troop atlas does not contain WFTX pages 10, 15 or 20. Build one
    // atlas per map from the installed effect pack, including modded images.
    internal sealed class SchemeEffects : IDisposable
    {
        internal static readonly int[] Ids = { 13, 15, 58, 59, 60, 62, 63, 64, 68, TroopMarchEffects.Effect,
            75, 77, 84, 86, 92, 105, 106, 107, 108 };
        internal static int Range(int id) => id switch { 105 => 3, 106 => 5, 107 => 4, _ => 0 };
        // Fires and emitted march particles can outlive their originating event.
        static SchemeEffects shared;
        internal static SchemeEffects Current => shared;
        internal static SchemeEffects Shared => shared ??= new SchemeEffects();
        internal static void ReleaseMap()
        {
            shared?.Dispose();
            shared = null;
        }
        internal sealed class Clip
        {
            internal readonly TextAsset frames;
            internal readonly int[] starts;
            internal float Duration => (starts.Length - 1) / 60f;

            internal Clip(EffectLibrary library, int id, SortedSet<int> pages, int travelCells = 0)
                : this(library.Definition(id), id, pages, travelCells) { }

            internal Clip(EffectData source, int id, SortedSet<int> pages, int travelCells = 0)
            {
                string suffix = travelCells > 0 && travelCells < Range(id) ? "_" + travelCells : "";
                frames = Resources.Load<TextAsset>("San11Schemes/Scheme" + id + suffix);
                EffectData.Check(frames, $"缺少计略粒子 {id}");
                var header = frames.GetData<uint>();
                EffectData.Check(header.Length >= 38 && header.Length % 19 == 0 &&
                    header[0] == 0x32465853 && header[1] == id && header[2] == source.Length &&
                    header[3] == header.Length / 19 - 1 && header[5] == 60 &&
                    (Range(id)==0 || header[7] == (suffix.Length==0 ? Range(id) : travelCells)) &&
                    header[6] == source.EntryTag(), $"计略 {id} 使用当前模组的特效定义");
                var samples = frames.GetData<Sample>();
                if (id == TroopMarchEffects.Effect)
                    EffectData.Check(samples[samples.Length - 1].tick == 359, "行军粒子需要完整的 360 帧采样");
                starts = IndexFrames(samples, header[4], pages);
            }

            internal static int[] IndexFrames(Unity.Collections.NativeArray<Sample> data, uint expectedPeak, SortedSet<int> pages)
            {
                EffectData.Check(data.Length >= 2, "计略帧数据");
                var starts = new int[data[data.Length - 1].tick + 2];
                uint usedPages = 0;
                int i = 1, peak = 0;
                for (int tick = 0; tick < starts.Length - 1; tick++)
                {
                    starts[tick] = i;
                    while (i < data.Length)
                    {
                        var s = data[i];
                        if (s.tick != tick) break;
                        i++;
                        EffectData.Check(s.type <= 3 && s.blend <= 1 && (uint)s.image < 32, "计略粒子格式");
                        usedPages |= 1u << s.image;
                    }
                    peak = Math.Max(peak, i - starts[tick]);
                }
                starts[starts.Length - 1] = i;
                EffectData.Check(i == data.Length && peak == expectedPeak, "计略帧索引");
                // Publish only pages from a fully validated clip, once per image.
                for (int page = 0; usedPages != 0; page++, usedPages >>= 1)
                    if ((usedPages & 1) != 0) pages.Add(page);
                return starts;
            }
        }

        readonly Dictionary<int, Clip> clips = new();
        readonly Dictionary<(int id, int cells), Clip> shortened = new();
        readonly List<(int tick, uint seed, Vector3 point, float scale, double time)> dying = new();
        readonly List<(MarchTrail trail, double time)> trails = new();
        internal event Action Releasing;
        internal MapFireParticles FireParticles { get; private set; }
        internal int DyingFires => dying.Count;
        readonly StageEffects fallback = new(appliedOnly: true);
        readonly EffectOverrides edits = new();
        readonly Vector4[] regions = new Vector4[32];
        readonly TroopBatch alpha = new(512), add = new(512);
        readonly TroopBatch fireAlpha = new(512), fireAdd = new(512);
        Texture2D atlas;
        Material normal, additive, fireNormal, fireAdditive;
        Mesh quad;
        bool loaded;
        internal int SampledCount => clips.Count;

        internal bool CanDrawFire()
        {
            if (!loaded) Load();
            return FireParticles != null || edits.Get(13) != null;
        }

        internal void DrawFire(int tick, uint seed, Vector3 point, float scale, Camera camera)
        {
            if (!camera || tick < 0 || !Core.FogIntel.IsWorldPosVisible(point)) return;
            if (!loaded) Load();
            var edit = edits.Get(13);
            if (edit != null)
                edit.Draw(tick/60f % edit.Design.Duration, point, Quaternion.identity, camera.transform.rotation,
                    scale, null, default, null, camera, 0);
            else
                FireParticles?.Draw(tick, seed, int.MaxValue, point, scale, camera, fireAlpha, fireAdd, regions);
        }

        internal void StopFire(int tick, uint seed, Vector3 point, float scale)
        {
            if (tick > 0 && FireParticles != null && edits.Get(13) == null)
                dying.Add((tick,seed,point,scale,Time.timeAsDouble));
        }

        // The gameplay cell and its MapObject may already have been reused.
        // Retain only the original point and particle clock, never the Fire.
        internal static void FinishFires(Camera camera)
        {
            if (shared == null) return;
            shared.DrawTails(camera, Time.timeAsDouble);
            shared.DrawMarchTails(camera, Time.timeAsDouble);
            shared.Flush(camera, 0);
        }

        internal void DrawMarch(MarchTrail trail, float age, Camera camera)
        {
            const int id = TroopMarchEffects.Effect;
            if (clips.TryGetValue(id, out var clip) && edits.Get(id) == null)
                trail.Draw(clip, trail.Tick, camera, alpha, add, regions);
            else
            {
                float duration = Duration(id);
                if (duration > 0)
                    Draw(id, age % duration, trail.Current.position, trail.Scale, camera, 0, trail.Current.rotation);
            }
        }

        internal void FinishMarch(MarchTrail trail)
        {
            const int id = TroopMarchEffects.Effect;
            if (trail.Tick >= 5 && clips.ContainsKey(id) && edits.Get(id) == null)
                trails.Add((trail, Time.timeAsDouble));
        }

        internal void DrawMarchTails(Camera camera, double now)
        {
            if (trails.Count == 0) return;
            var clip = clips[TroopMarchEffects.Effect];
            for (int i = trails.Count - 1; i >= 0; --i)
            {
                var (trail, time) = trails[i];
                int age = 1 + (int)((now - time) * 60);
                if (age > MarchTrail.MaxAge) trails.RemoveAt(i);
                else if (camera) trail.Draw(clip, trail.Tick + age, camera, alpha, add, regions);
            }
        }

        internal void DrawTails(Camera camera, double now)
        {
            if (dying.Count == 0) return;
            if (!Core.GameSetting.Instance.UseParticleFire || edits.Get(13) != null)
            {
                dying.Clear();
                return;
            }
            for (int i = dying.Count-1; i >= 0; i--)
            {
                var flame = dying[i];
                int age = (int)((now-flame.time)*60);
                if (age > FireParticles.MaxAge)
                {
                    dying.RemoveAt(i);
                    continue;
                }
                if (camera && Core.FogIntel.IsWorldPosVisible(flame.point))
                    FireParticles.Draw(flame.tick+age,flame.seed,flame.tick,flame.point,flame.scale,
                        camera,fireAlpha,fireAdd,regions);
            }
        }

        CameraParticles.CriticalPreparation critical;

        internal CameraParticles OpenCritical(Canvas hud)
        {
            if (!hud || edits.Get(CameraParticles.SchemeCriticalId) != null) return null;
            try
            {
                if (critical == null || !critical.clip.frames)
                    critical = new CameraParticles.CriticalPreparation(new EffectLibrary());
                return critical.Open(hud);
            }
            catch (Exception e)
            {
                Debug.LogWarning("计略会心改用图层播放，" + e.Message);
                return null;
            }
        }

        static Material FireMaterial(Material source)
        {
            var result = new Material(source);
            if (result.HasProperty("_FireFade"))
            {
                result.SetFloat("_FireFade", .2f * (Core.Scenario.Cur?.Map?.GridSize ?? 20f));
                result.EnableKeyword("SAN11_SOFT_FIRE");
            }
            return result;
        }

        IEnumerator<object> preparation;

        // 第一次出手和计略共用同一套材质。分段加载只读资源，保留首次绘制时同步完成的入口。
        void Load()
        {
            while (PrepareStep(false)) { }
        }

        internal bool PrepareStep(bool warmMaterials = true)
        {
            if (loaded) return false;
            try
            {
                preparation ??= LoadParts(warmMaterials);
                if (preparation.MoveNext()) return true;
            }
            catch (Exception e)
            {
                clips.Clear();
                shortened.Clear();
                FireParticles = null;
                Debug.LogWarning("计略特效改用图层播放，" + e.Message);
            }
            preparation?.Dispose();
            preparation = null;
            loaded = true;
            return false;
        }

        IEnumerator<object> LoadParts(bool warmMaterials)
        {
            var textures = new List<Texture2D>();
            try
            {
                var bank = Loader.ObjectLoader.LoadObject<San11TroopLibrary>(San11TroopLibrary.Path);
                if (!bank || !bank.quad || !bank.alpha || !bank.additive ||
                    !bank.alpha.shader || !bank.additive.shader ||
                    !bank.alpha.shader.isSupported || !bank.additive.shader.isSupported) yield break;
                if (warmMaterials)
                {
                    // Unity 首次读取主纹理可能会同步载入贴图。不要留到 TroopCast.Begin。
                    yield return null;
                    _ = bank.alpha.mainTexture;
                    yield return null;
                    _ = bank.additive.mainTexture;
                    yield return null;
                }
                var library = new EffectLibrary();
                var pages = new SortedSet<int>();
                foreach (int id in Ids)
                {
                    try
                    {
                        var definition = library.Definition(id);
                        var clip = new Clip(definition, id, pages);
                        clips.Add(id, clip);
                        if (id == 13) FireParticles = new MapFireParticles(clip);
                        for (int n = 2; n < Range(id); n++)
                            shortened.Add((id,n), new Clip(definition,id,pages,n));
                    }
                    catch (Exception e) { Debug.LogWarning(e.Message); }
                    yield return null;
                }
                if (clips.Count == 0) yield break;
                var source = library.Atlas;
                yield return null;
                foreach (int page in pages)
                {
                    var pixels = source.Pixels(out int w, out int h, page);
                    var tile = new Texture2D(w, h, TextureFormat.RGBA32, false);
                    textures.Add(tile);
                    tile.SetPixels32(pixels);
                    tile.Apply();
                    yield return null;
                }
                atlas = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                    { name = "Scheme WFTX", wrapMode = TextureWrapMode.Clamp };
                var rects = atlas.PackTextures(textures.ToArray(), 4, 2048, true);
                int i = 0;
                foreach (int page in pages)
                {
                    var r = rects[i++];
                    regions[page] = new Vector4(r.x, r.y, r.width, r.height);
                }
                normal = new Material(bank.alpha) { mainTexture = atlas };
                additive = new Material(bank.additive) { mainTexture = atlas };
                fireNormal = FireMaterial(normal);
                fireAdditive = FireMaterial(additive);
                quad = bank.quad;
                if (warmMaterials && critical == null)
                {
                    yield return null;
                    // 会心与地面计略读同一份 WFTX。可选素材出错时不影响已准备好的地图效果。
                    try { critical = new CameraParticles.CriticalPreparation(library); }
                    catch (Exception e) { Debug.LogWarning("跳过计略会心预载，" + e.Message); }
                }
            }
            finally { foreach (var t in textures) San11Renderer.Free(t); }
        }

        // Edits marked "apply" take precedence. A changed KSEF falls back to
        // its actual layers instead of sampling frames from a different pack.
        bool Find(int id, int cells, out Clip clip)
        {
            if (cells >= 2 && cells < Range(id) && shortened.TryGetValue((id,cells),out clip)) return true;
            return clips.TryGetValue(id,out clip);
        }

        internal float Duration(int id, int travelCells = 0)
        {
            if (!loaded) Load();
            if (Find(id, travelCells, out var clip))
                return edits.Get(id)?.Design.Duration ?? clip.Duration;
            return fallback.Get(id)?.Duration ?? 0;
        }

        internal void Draw(int id, float age, Vector3 position, float scale, Camera camera, int layer,
            Quaternion? heading = null, int travelCells = 0)
        {
            if (!camera || age < 0 || !Core.FogIntel.IsWorldPosVisible(position)) return;
            if (!loaded) Load();
            var basis = heading ?? Quaternion.identity;
            if (!Find(id, travelCells, out var clip))
            {
                fallback.Draw(id, age, position, basis, scale, camera, layer);
                return;
            }
            var rotation = camera.transform.rotation;
            var edit = edits.Get(id);
            if (edit != null)
                edit.Draw(age, position, basis, rotation, scale, null, default, null, camera, layer);
            else
            {
                bool fire = id is 13 or 15 or >= 105 and <= 108;
                San11TroopEffect.AppendFrame(clip.frames, clip.starts, (int)(age * 60),
                    fire ? fireAlpha : alpha, fire ? fireAdd : add,
                    position, basis, rotation, scale, regions);
            }
        }

        internal void Flush(Camera camera, int layer)
        {
            alpha.Flush(quad, normal, camera, layer);
            add.Flush(quad, additive, camera, layer);
            fireAlpha.Flush(quad, fireNormal, camera, layer);
            fireAdd.Flush(quad, fireAdditive, camera, layer);
        }

        public void Dispose()
        {
            Releasing?.Invoke();
            Releasing = null;
            trails.Clear();
            loaded = true;
            preparation?.Dispose();
            preparation = null;
            edits.Dispose();
            fallback.Dispose();
            clips.Clear();
            shortened.Clear();
            FireParticles = null;
            dying.Clear();
            critical = null;
            San11Renderer.Free(normal);
            San11Renderer.Free(additive);
            San11Renderer.Free(fireNormal);
            San11Renderer.Free(fireAdditive);
            San11Renderer.Free(atlas);
        }
    }
}
