using System;
using UnityEngine;
using Sample = Sango.Render.San11TroopEffect.Sample;

namespace Sango.Core.San11
{
    // The five KSEF systems are attached to camera node 1. The offline sampler
    // looks down -Z, so these are local quads, independent of Unity camera zoom.
    internal sealed class SeasonParticles : IDisposable
    {
        internal const int Rate = 60;
        internal static int EffectId(SeasonType season) => season switch
        {
            SeasonType.Spring => 0, SeasonType.Summer => 1,
            SeasonType.Autumn => 2, SeasonType.Winter => 3,
            _ => throw new ArgumentOutOfRangeException(nameof(season))
        };

        internal sealed class Clip
        {
            internal readonly TextAsset frames;
            readonly int[] offsets;
            internal int Count => offsets.Length - 1;
            internal int Peak { get; }

            internal Clip(EffectLibrary bank, int id, bool[] used)
            {
                frames = Resources.Load<TextAsset>("San11Season/Season" + id);
                Data.Check(frames, $"缺少季节粒子 {id}");
                var source = bank.Definition(id);
                var header = frames.GetData<uint>();
                Data.Check(header.Length >= 38 && header.Length % 19 == 0 &&
                    header[0] == 0x32465853 && header[1] == id && header[2] == source.Length &&
                    header[3] == header.Length/19-1 && header[5] == Rate &&
                    header[6] == source.EntryTag(), $"季节粒子 {id} 与 KSEF 不匹配");

                var data = frames.GetData<Sample>();
                offsets = new int[data[data.Length-1].tick + 2];
                int i = 1;
                for (int tick = 0; tick < Count; ++tick)
                {
                    offsets[tick] = i;
                    float z = float.NegativeInfinity;
                    while (i < data.Length && data[i].tick == tick)
                    {
                        var s = data[i++];
                        Data.Check(s.type <= 3 && s.blend <= 1 && (uint)s.image < used.Length &&
                            s.position.z >= z && s.position.z < 0, "季节粒子顺序");
                        used[s.image] = true;
                        z = s.position.z;
                    }
                    Peak = Math.Max(Peak, i-offsets[tick]);
                }
                offsets[Count] = i;
                Data.Check(i == data.Length && Peak == header[4] && Peak <= 4096, "季节帧索引");
            }

            internal void Range(int tick, out int start, out int end)
            {
                if ((uint)tick >= Count) { start = end = 0; return; }
                start = offsets[tick];
                end = offsets[tick+1];
            }
        }

        readonly Clip clouds, season;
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
        int lastFrame = -1;
        Vector2 lastSize;

        internal int Duration => Rate + season.Count;
        internal Mesh Mesh => mesh;

        internal SeasonParticles(EffectLibrary bank, SeasonType target, Canvas hud)
        {
            var used = new bool[regions.Length];
            clouds = new Clip(bank, 26, used);
            season = new Clip(bank, EffectId(target), used);
            int n = clouds.Peak + season.Peak;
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
                atlas = new Texture2D(512,512,TextureFormat.RGBA32,false) {
                    name="Season WFTX", wrapMode=TextureWrapMode.Clamp, filterMode=FilterMode.Bilinear
                };
                FillAtlas(bank.Atlas,used);
                var shader = Resources.Load<Shader>("San11Season");
                Data.Check(shader && shader.isSupported, "季节着色器");
                material = new Material(shader) { mainTexture=atlas };
                mesh = new Mesh { name="Season particles" };
                mesh.MarkDynamic();

                // Use the same transform as the game's nested window canvases.
                // Its orthographic UI camera sits inside UIRoot, with a far plane
                // of 10. A second root at UIRoot.planeDistance (100) is clipped.
                var go = new GameObject("Season particles", typeof(RectTransform), typeof(Canvas),
                    typeof(CanvasGroup),typeof(CanvasRenderer)) { layer=LayerMask.NameToLayer("UI") };
                canvas = go.GetComponent<Canvas>();
                var rect = (RectTransform)go.transform;
                rect.SetParent(hud.transform,false);
                rect.SetAsFirstSibling();
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                canvas.overrideSorting = true;
                canvas.sortingLayerID = hud.sortingLayerID;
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

        // WFTX 9/21 occupy the first two 256² cells. Only upload the 128²
        // pages used by this season into the other half, without resampling.
        void FillAtlas(Data source, bool[] used)
        {
            int small = 0;
            for (int i=0; i<used.Length; ++i)
            {
                if (!used[i]) continue;
                var pixels = source.Pixels(out int w,out int h,i);
                bool large = i==9 || i==21;
                Data.Check(w == h && w == (large ? 256 : 128) && (large || small<8), "季节图集尺寸");
                int x = large ? (i==9 ? 0 : 256) : (small%4)*128;
                int y = large ? 0 : 256+(small/4)*128;
                if (!large) ++small;
                atlas.SetPixels32(x,y,w,h,pixels);
                regions[i] = new Vector4(x,y,w,h)/512;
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

        // 5A0C20 / 441B80 set a 30° vertical field of view. The original
        // mask covers 16:9. Crop vertically on wider screens to avoid bare edges.
        internal static float FocalLength(Vector2 size) =>
            Mathf.Max(size.y, size.x*9/16) * .5f / Mathf.Tan(15*Mathf.Deg2Rad);

        internal void Build(int frame, Vector2 size)
        {
            clouds.Range(frame,out int a,out int aEnd);
            season.Range(frame-Rate,out int b,out int bEnd);
            var first = clouds.frames.GetData<Sample>();
            var second = season.frames.GetData<Sample>();
            float focal = FocalLength(size);
            int count = 0;
            // Both spans are sorted from far to near by Baker. Interleave
            // them so that rays can pass behind clouds while petals cross in front.
            while (a<aEnd || b<bEnd)
            {
                bool cloud = b==bEnd || (a<aEnd && first[a].position.z <= second[b].position.z);
                Put(count++ * 4, cloud ? first[a++] : second[b++], focal);
            }
            mesh.Clear();
            if (count==0) return;
            mesh.SetVertices(positions,0,count*4);
            mesh.SetColors(colors,0,count*4);
            mesh.SetUVs(0,coords,0,count*4);
            mesh.SetUVs(1,modes,0,count*4);
            mesh.SetTriangles(triangles,0,count*6,0);
        }

        static Vector3 Project(Vector3 p,float focal) => new Vector3(p.x,p.y,0) * (focal/-p.z);

        void Put(int v,Sample s,float focal)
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
            positions[v] = Project(s.position-x-y,focal);
            positions[v+1] = Project(s.position+x-y,focal);
            positions[v+2] = Project(s.position+x+y,focal);
            positions[v+3] = Project(s.position-x+y,focal);
            var r = regions[s.image];
            var uv = s.uv;
            // Bilinear filtering must not cross into the adjacent frame/page.
            // A half texel in atlas space also handles flipped source frames.
            float dx = Mathf.Sign(uv.z-uv.x)*(.5f/512);
            float dy = Mathf.Sign(uv.w-uv.y)*(.5f/512);
            float left = r.x + uv.x*r.z + dx, right = r.x + uv.z*r.z - dx;
            float top = r.y + uv.y*r.w + dy, bottom = r.y + uv.w*r.w - dy;
            coords[v] = new Vector2(left,bottom);
            coords[v+1] = new Vector2(right,bottom);
            coords[v+2] = new Vector2(right,top);
            coords[v+3] = new Vector2(left,top);
            uint c = s.tint;
            var color = new Color32((byte)(c>>16),(byte)(c>>8),(byte)c,(byte)(c>>24));
            for (int i=v; i<v+4; ++i)
            {
                colors[i] = color;
                modes[i] = new Vector2(s.blend,0);
            }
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
