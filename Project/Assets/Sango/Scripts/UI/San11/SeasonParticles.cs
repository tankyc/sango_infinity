using System;
using UnityEngine;
using Sample = Sango.Render.San11TroopEffect.Sample;

namespace Sango.Core.San11
{
    internal sealed class SeasonParticles : CameraParticles
    {
        internal SeasonParticles(EffectLibrary bank, SeasonType target, Canvas hud, SeasonPreparation ready = null)
            : base(bank, hud, EffectId(target), -1, ready) { }

        internal static int EffectId(SeasonType season) => season switch
        {
            SeasonType.Spring => 0, SeasonType.Summer => 1,
            SeasonType.Autumn => 2, SeasonType.Winter => 3,
            _ => throw new ArgumentOutOfRangeException(nameof(season))
        };

    }

    // Seasons, group 3 flats and scheme criticals share camera node 1. Baker looks down
    // -Z, so these are local quads, independent of Unity camera zoom.
    internal class CameraParticles : IDisposable
    {
        internal const int Rate = 60;
        internal const int SchemeCriticalId = 79;

        // 5910FC uses the caster for visibility. Effect157 itself is attached
        // to the camera and supplies its own imagery without a WFTX scratch page.
        internal static CameraParticles SchemeCritical(EffectLibrary bank, Canvas hud) =>
            new CameraParticles(bank, hud, SchemeCriticalId, -1);

        // 仅在当前地图内复用帧索引和解码后的页面。画布、网格与材质仍由每次播放独立持有。
        internal sealed class CriticalPreparation
        {
            internal readonly Clip clip;
            internal readonly System.Collections.Generic.List<(int page, int w, int h, Color32[] pixels)> pages = new();

            internal CriticalPreparation(EffectLibrary bank)
            {
                var used = new bool[33];
                clip = new Clip(bank, SchemeCriticalId, used);
                for (int i = 0; i < 32; ++i)
                {
                    if (!used[i]) continue;
                    var pixels = bank.Atlas.Pixels(out int w, out int h, i);
                    pages.Add((i, w, h, pixels));
                }
            }

            internal CameraParticles Open(Canvas hud) =>
                new CameraParticles(null, hud, SchemeCriticalId, -1, critical: this);
        }

        // 59801D / 598033 / 598049 pass flat picture numbers. The three
        // fire captions use effect_spell0..2 (116..118) with a private page 32.
        internal static bool IsCaption(int file) => file is 121 or 122 or 123 or 126 or 127;

        internal static CameraParticles CutIn(EffectLibrary bank, int file, Canvas hud)
        {
            Data.Check(IsCaption(file) || (uint)(file-131) < 62, "部队切入图号");
            var flat = bank.Index.flats[file];
            Data.Check(flat.row == 0 && flat.effect == (file < 131 ? file-5 : 115), "部队切入图索引");
            return new CameraParticles(bank, hud, flat.effect, file);
        }

        // 最后一旬逐帧准备一次，实际遮屏前不创建 Canvas、材质、网格或纹理。
        // 不跨帧保存 NativeArray，只保留 TextAsset、托管帧索引和已解码像素。
        internal sealed class SeasonPreparation
        {
            internal readonly int id;
            internal readonly EffectLibrary bank = new();
            readonly ResourceRequest clouds, tail;
            readonly bool[] used = new bool[33];
            internal Clip first, second;
            internal readonly Color32[][] pages = new Color32[32][];
            int next = -1;
            internal bool Ready => next == pages.Length && first.frames && second.frames;

            internal SeasonPreparation(SeasonType season)
            {
                id = SeasonParticles.EffectId(season);
                clouds = Resources.LoadAsync<TextAsset>("San11Season/Season26");
                tail = Resources.LoadAsync<TextAsset>("San11Season/Season" + id);
            }

            internal void Step()
            {
                if (first == null)
                {
                    if (clouds.isDone) first = new Clip(bank, 26, used, loaded: clouds.asset as TextAsset);
                    return;
                }
                if (second == null)
                {
                    if (tail.isDone) second = new Clip(bank, id, used, loaded: tail.asset as TextAsset);
                    return;
                }
                if (next < 0)
                {
                    _ = bank.Atlas;
                    next = 0;
                    return;
                }
                while (next < pages.Length)
                {
                    int i = next++;
                    if (!used[i]) continue;
                    pages[i] = bank.Atlas.Pixels(out _, out _, i);
                    return;
                }
            }
        }

        internal sealed class Clip
        {
            internal readonly TextAsset frames;
            readonly int[] offsets;
            internal int Count => offsets.Length - 1;
            internal int Peak { get; }

            internal Clip(EffectLibrary bank, int id, bool[] used, bool cutIn = false, TextAsset loaded = null)
            {
                string path = id == SchemeCriticalId ? "San11Schemes/Scheme" :
                    cutIn ? "San11CutIn/CutIn" : "San11Season/Season";
                frames = loaded ? loaded : Resources.Load<TextAsset>(path + id);
                Data.Check(frames, $"缺少屏幕粒子 {id}");
                var source = bank.Definition(id);
                var header = frames.GetData<uint>();
                Data.Check(header.Length >= 38 && header.Length % 19 == 0 &&
                    header[0] == 0x32465853 && header[1] == id && header[2] == source.Length &&
                    header[3] == header.Length/19-1 && header[5] == Rate &&
                    header[6] == source.EntryTag(), $"屏幕粒子 {id} 与 KSEF 不匹配");

                // 每条记录 76 字节。只在此处借用视图，不跨帧保存原生资源的引用。
                var data = frames.GetData<Sample>();
                offsets = new int[data[data.Length-1].tick + 2];
                int i = 1;
                for (int tick = 0; tick < Count; ++tick)
                {
                    offsets[tick] = i;
                    float z = float.NegativeInfinity;
                    while (i < data.Length && data[i].tick == tick)
                    {
                        Sample s = data[i++];
                        Data.Check(s.type <= 3 && s.blend <= 1 && (uint)s.image < used.Length &&
                            s.position.z >= z && s.position.z < 0, "屏幕粒子顺序");
                        used[s.image] = true;
                        z = s.position.z;
                    }
                    Peak = Math.Max(Peak, i-offsets[tick]);
                }
                offsets[Count] = i;
                Data.Check(i == data.Length && Peak == header[4] && Peak <= 4096, "屏幕粒子帧索引");
            }

            internal void Range(int tick, out int start, out int end)
            {
                if ((uint)tick >= Count) { start = end = 0; return; }
                start = offsets[tick];
                end = offsets[tick+1];
            }
        }

        readonly Clip firstClip, secondClip;
        readonly Vector4[] regions = new Vector4[33];
        readonly Texture2D atlas;
        readonly Material material;
        readonly Mesh mesh;
        readonly Vector3[] positions;
        readonly Vector2[] coords, modes;
        readonly Color32[] colors;
        readonly int[] triangles;
        readonly Canvas canvas;
        readonly CanvasRenderer renderer;
        internal void SetOpacity(float alpha) => renderer.SetAlpha(alpha);
        int lastFrame = -1;
        Vector2 lastSize;

        internal int Duration => secondClip == null ? firstClip.Count : Rate + secondClip.Count;
        internal Mesh Mesh => mesh;

        protected CameraParticles(EffectLibrary bank, Canvas hud, int id, int file, SeasonPreparation ready = null,
            CriticalPreparation critical = null)
        {
            bool cutIn = file >= 0;
            bool season = !cutIn && id != SchemeCriticalId;
            if (!season || ready == null || ready.id != id || ready.bank != bank || !ready.Ready) ready = null;
            bool[] used = null;
            if (critical != null) firstClip = critical.clip;
            else if (ready != null)
            {
                firstClip = ready.first;
                secondClip = ready.second;
            }
            else
            {
                used = new bool[regions.Length];
                firstClip = new Clip(bank, season ? 26 : id, used, cutIn);
                if (season) secondClip = new Clip(bank, id, used);
            }
            int n = firstClip.Peak + (secondClip?.Peak ?? 0);
            positions = new Vector3[n*4];
            coords = new Vector2[n*4];
            modes = new Vector2[n*4];
            colors = new Color32[n*4];
            triangles = new int[n*6];
            for (int i=0; i<n; ++i)
            {
                int v = i*4, t = i*6;
                triangles[t] = triangles[t+3] = v;
                triangles[t+1] = v+1;
                triangles[t+2] = triangles[t+4] = v+2;
                triangles[t+5] = v+3;
            }

            try
            {
                string name = cutIn ? "Cut-in " + file : season ? "Season particles" : "Scheme critical";
                atlas = new Texture2D(cutIn ? 1024 : 512,512,TextureFormat.RGBA32,false) {
                    name=name + " WFTX", wrapMode=TextureWrapMode.Clamp, filterMode=FilterMode.Bilinear
                };
                FillAtlas(bank,used,file,ready,critical);
                var shader = Resources.Load<Shader>("San11Season");
                Data.Check(shader && shader.isSupported, "屏幕粒子着色器");
                material = new Material(shader) { mainTexture=atlas };
                mesh = new Mesh { name=name };
                mesh.MarkDynamic();

                // Use the same transform as the game's nested window canvases.
                // Its orthographic UI camera sits inside UIRoot, with a far plane
                // of 10. A second root at UIRoot.planeDistance (100) is clipped.
                var go = new GameObject(name, typeof(RectTransform), typeof(Canvas),
                    typeof(CanvasGroup),typeof(CanvasRenderer)) { layer=LayerMask.NameToLayer("UI") };
                canvas = go.GetComponent<Canvas>();
                var rect = (RectTransform)go.transform;
                rect.SetParent(hud.transform,false);
                rect.SetAsFirstSibling();
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                // 5A1D50 / 43D340: the particle pass precedes all 2D windows.
                // The cut-in prefab itself belongs to Pop/500 for custom images.
                canvas.overrideSorting = true;
                canvas.sortingLayerID = hud.rootCanvas.sortingLayerID;
                canvas.sortingOrder = -100; // window_game sorts at -50
                canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1;
                var group = go.GetComponent<CanvasGroup>();
                group.ignoreParentGroups = true;
                group.blocksRaycasts = false;
                renderer = go.GetComponent<CanvasRenderer>();
                renderer.SetMaterial(material,atlas);
            }
            catch { Dispose(); throw; }
        }

        // 4142B0 writes page 32 at (0,0) in a 512² texture, even for the
        // 256² calligraphy sheets. Their authored UVs use only the first quarter.
        void FillAtlas(EffectLibrary bank, bool[] used, int file, SeasonPreparation ready, CriticalPreparation critical)
        {
            int small = 0, largeCount = 0;
            void PutPage(int i, int w, int h, Color32[] pixels)
            {
                bool large = w==256;
                Data.Check(w == h && (large ? largeCount<2 : w==128 && small<8), "屏幕粒子图集尺寸");
                int x = large ? largeCount++*256 : (small%4)*128;
                int y = large ? 0 : 256+(small/4)*128;
                if (!large) ++small;
                atlas.SetPixels32(x,y,w,h,pixels);
                regions[i] = new Vector4((float)x/atlas.width,y/512f,(float)w/atlas.width,h/512f);
            }
            if (critical != null)
            {
                foreach (var page in critical.pages) PutPage(page.page, page.w, page.h, page.pixels);
            }
            else
            {
                var source = bank.Atlas;
                for (int i=0; i<32; ++i)
                {
                    if (ready == null ? !used[i] : ready.pages[i] == null) continue;
                    Color32[] pixels;
                    int w, h;
                    if (ready != null)
                    {
                        source.Picture(i, out w, out h, out _, out _);
                        pixels = ready.pages[i];
                    }
                    else pixels = source.Pixels(out w, out h, i);
                    PutPage(i,w,h,pixels);
                }
            }
            if (file >= 0)
            {
                var pixels = bank.FlatPixels(file,out int w,out int h);
                Data.Check(used[32] && w == h && w == (file < 131 ? 256 : 512), "切入图尺寸");
                atlas.SetPixels32(512,0,w,h,pixels);
                regions[32] = new Vector4(.5f,0,.5f,1);
            }
            atlas.Apply(false,true);
        }

        internal void Draw(int frame)
        {
            var size = ((RectTransform)canvas.transform).rect.size;
            if (frame==lastFrame && size==lastSize) return;
            lastFrame = frame;
            lastSize = size;
            Build(frame,size);
            renderer.SetMesh(mesh);
        }

        // 5A0C20 / 441B80 set a 30° vertical field of view. Only the seasonal
        // cloud needs to fill a 16:9 mask. Keep the lettering at the same height
        // on ultrawide screens; the cut-in's own dimmer already spans them.
        float FocalLength(Vector2 size) =>
            (secondClip == null ? size.y : Mathf.Max(size.y, size.x*9/16)) * .5f / Mathf.Tan(15*Mathf.Deg2Rad);

        internal void Build(int frame, Vector2 size)
        {
            firstClip.Range(frame,out int a,out int aEnd);
            int b=0, bEnd=0;
            secondClip?.Range(frame-Rate,out b,out bEnd);
            Unity.Collections.NativeArray<Sample> first = a == aEnd ? default : firstClip.frames.GetData<Sample>();
            Unity.Collections.NativeArray<Sample> second = b == bEnd ? default : secondClip.frames.GetData<Sample>();
            float focal = FocalLength(size);
            int count = 0;
            if (secondClip == null)
            {
                // Baker's stable Z sort preserves insertion order for exact ties.
                // 4420A0 inserts after the bucket head, so for coplanar quads
                // the first stays first, then the others are traversed backwards.
                while (a<aEnd)
                {
                    Sample head = first[a++];
                    Put(count++ * 4, head, focal);
                    int rest = a;
                    while (a<aEnd && first[a].position.z == head.position.z) ++a;
                    for (int i=a-1; i>=rest; --i) Put(count++ * 4, first[i], focal);
                }
            }
            else
            {
                // Interleave seasons and clouds so rays can pass behind the clouds.
                while (a<aEnd || b<bEnd)
                {
                    bool cloud = b==bEnd || (a<aEnd && first[a].position.z <= second[b].position.z);
                    if (cloud) Put(count++ * 4, first[a++], focal);
                    else Put(count++ * 4, second[b++], focal);
                }
            }
            mesh.Clear();
            if (count==0) return;
            mesh.SetVertices(positions,0,count*4);
            mesh.SetColors(colors,0,count*4);
            mesh.SetUVs(0,coords,0,count*4);
            mesh.SetUVs(1,modes,0,count*4);
            mesh.SetTriangles(triangles,0,count*6,0);
        }

        void Project(int vertex,Vector3 p,float focal,in Sample s)
        {
            positions[vertex] = new Vector3(p.x,p.y,0) * (focal/-p.z);
            // Keep relative clip W for the camera-facing ribbons of effect 79.
            // The orthographic UI camera otherwise interpolates UVs affinely.
            modes[vertex] = new Vector2(s.blend,p.z/s.position.z);
        }

        void Put(int v,in Sample s,float focal)
        {
            Vector3 x = s.right, y = s.up;
            if (s.type < 2)
            {
                float angle = s.type==0 ? 0 : s.angle;
                x = new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),0);
                y = new Vector3(-x.y,x.x,0);
            }
            else if (s.type==3)
            {
                var axis = Vector3.Cross(y,Vector3.forward).normalized;
                if (axis!=Vector3.zero) x = axis;
            }
            x *= s.width*.5f;
            y *= s.height*.5f;
            Project(v,s.position-x-y,focal,s);
            Project(v+1,s.position+x-y,focal,s);
            Project(v+2,s.position+x+y,focal,s);
            Project(v+3,s.position-x+y,focal,s);
            var r = regions[s.image];
            var uv = s.uv;
            // Bilinear filtering must not cross into the adjacent frame/page.
            // A half texel in atlas space also handles flipped source frames.
            float dx = Mathf.Sign(uv.z-uv.x)*(.5f/atlas.width);
            float dy = Mathf.Sign(uv.w-uv.y)*(.5f/512);
            float left = r.x + uv.x*r.z + dx, right = r.x + uv.z*r.z - dx;
            float top = r.y + uv.y*r.w + dy, bottom = r.y + uv.w*r.w - dy;
            coords[v] = new Vector2(left,bottom);
            coords[v+1] = new Vector2(right,bottom);
            coords[v+2] = new Vector2(right,top);
            coords[v+3] = new Vector2(left,top);
            uint c = s.tint;
            var color = new Color32((byte)(c>>16),(byte)(c>>8),(byte)c,(byte)(c>>24));
            for (int i=v; i<v+4; ++i) colors[i] = color;
        }

        public void Dispose()
        {
            if (canvas)
            {
                canvas.enabled = false;
                San11Renderer.Free(canvas.gameObject);
            }
            San11Renderer.Free(mesh);
            San11Renderer.Free(material);
            San11Renderer.Free(atlas);
        }
    }
}
