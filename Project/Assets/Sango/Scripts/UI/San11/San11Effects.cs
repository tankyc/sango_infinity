using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sango.Core.San11
{
    // KSEF0131. Keep offsets relative to their owner (blob, system, spawn
    // descriptor or template), just like 46D030 / 45B7C0 / 45BF00.
    internal sealed class San11Effects
    {
        [System.Serializable]
        public struct Particle
        {
            public Vector3 Origin, Velocity, Axis;
            public float Angle, Life;
        }

        [System.Serializable]
        public struct Layer
        {
            public int Image, Blend, Type;
            public float Width, Height;
            public Particle[] Particles;
            public Color32 Color;
            public int Mode, Samples;
            public float Rate, Interval, Fade;
            public Vector4[] Frames;

            public Vector4 Frame(float age, float normalized, int start)
            {
                int offset = Mode==1 ? (int)(age*Rate) : Mode==2 ? (int)(normalized*Rate) : 0;
                return Frames[(start+offset)%Frames.Length];
            }
        }
        public readonly Dictionary<int,List<Layer>> Definitions = new Dictionary<int,List<Layer>>();
        internal readonly Dictionary<int,(int length,uint tag)> Entries = new();
        public readonly Dictionary<int,(Color32[] pixels,int w,int h)> Textures = new Dictionary<int,(Color32[],int,int)>();

        public San11Effects(San11Archive archive, bool duel, CancellationToken stop)
            : this(archive, duel ? 185 : 218, duel ? 217 : 241, stop) { }

        internal San11Effects(San11Archive archive, int first, int last, CancellationToken stop)
        {
            Data atlas = archive.Read(124, "WFTX0010");
            for (int id = first; id <= last; ++id)
            {
                stop.ThrowIfCancellationRequested();
                Data m = archive.Read(125 + id, "KSEF0131");
                Entries.Add(id, (m.Length,m.EntryTag()));
                var layers = Decode(m, id == San11AudienceFire.Effect || id == San11AudienceFire.CouncilEffect);
                Definitions.Add(id, layers);
                foreach (var layer in layers)
                {
                    if (Textures.ContainsKey(layer.Image)) continue;
                    Color32[] pixels = atlas.Pixels(out int w,out int h,layer.Image);
                    Textures.Add(layer.Image,(pixels,w,h));
                }
            }
        }

        internal static List<Layer> Decode(Data m, bool placed = false)
        {
            Data.Check(m.Int(8) == m.Length && m.Int(12) == 1 && m.Int(16) == 20 &&
                m.Int(100) == 1 && m.Int(104) == 1 && m.Int(188) == m.Length - 188, "KSEF container");
            var layers = new List<Layer>();
            int n = m.Int(204), table = checked(188 + m.Int(220));
            m.Range(table,4,n);
            Data.Check(n > 0 && n <= 4, "KSEF roots");
            for (int j = 0; j < n; j++) SystemAt(m,checked(188 + m.Int(table + j*4)),0,layers,placed);
            return layers;
        }

        // 795980 shape dispatch. Sample once on the worker so the simulation
        // never draws from combat RNG or allocates per-frame particle state.
        static Vector3 Point(Data m,int p,System.Random random)
        {
            if (p==0) return Vector3.zero;
            int kind=m.Int(p+4);
            Matrix4x4 matrix=m.Matrix(p+16);
            if (kind==10) return matrix.GetColumn(3);
            float Unit() => (float)random.NextDouble();
            float Read(int i) => m.Float(p+80+4*i);
            float radius=Read(0);
            // 469D90 samples the local XZ rectangle before applying the shape matrix.
            if (kind==5) return matrix.MultiplyPoint3x4(new Vector3(
                (Unit()-.5f)*radius,0,(Unit()-.5f)*Read(1)));
            // 469380 box and 469F90 conical surface (map effects 42 and 67).
            if (kind==1) return matrix.MultiplyPoint3x4(new Vector3(
                (Unit()-.5f)*radius,(Unit()-.5f)*Read(1),(Unit()-.5f)*Read(2)));
            if (kind==7)
            {
                float azimuth=Mathf.Lerp(Read(2),Read(3),Unit());
                float height=Read(6), length=Mathf.Sqrt(radius*radius+Unit()*Read(5));
                float horizontal=length*Mathf.Sqrt(Mathf.Max(0,1-height*height));
                return matrix.MultiplyPoint3x4(new Vector3(horizontal*Mathf.Sin(azimuth),
                    height*length,horizontal*Mathf.Cos(azimuth)));
            }
            if (kind==9) return matrix.MultiplyPoint3x4(Vector3.up*((Unit()-.5f)*radius));
            int k=kind==0 || kind==2 || kind==4 ? 2 : 1;
            float angle=Mathf.Lerp(Read(k),Read(k+1),Unit());
            float y=0;
            if (kind==0 || kind==3)
            {
                // 468F00 volume of spherical shell, 469920 sphere surface.
                float height=Mathf.Lerp(Read(kind==0 ? 7 : 5),Read(kind==0 ? 8 : 6),Unit());
                if (kind==0)
                {
                    float outer=Read(1);
                    float q=outer!=0 ? radius/outer : 0;
                    radius=outer*Mathf.Pow(Mathf.Lerp(q*q*q,1,Unit()),1f/3);
                }
                y=height*radius;
                radius*=Mathf.Sqrt(Mathf.Max(0,1-height*height));
            }
            else if (kind==2 || kind==4)
            {
                if (kind==2) y=(Unit()-.5f)*Read(4);
                radius=Mathf.Sqrt(radius*radius+Unit()*Read(kind==2 ? 5 : 4));
            }
            else if (kind==6) y=(Unit()-.5f)*Read(3);
            else Data.Check(kind==8,"KSEF shape");
            return matrix.MultiplyPoint3x4(new Vector3(radius*Mathf.Sin(angle),y,radius*Mathf.Cos(angle)));
        }

        // 7957A0[2] -> 466740, the second scalar is a radius, not an endpoint.
        internal static float Variation(float center, float radius, float unit) =>
            center + (unit - .5f) * radius * 2;

        static Particle[] Emit(Data m,int spawn,int origin)
        {
            var rng=new System.Random(spawn);
            int Offset(int i) => m.Int(spawn+i*4)==0 ? 0 : checked(spawn+m.Int(spawn+i*4));
            float Curve(int i,float fallback)
            {
                int p=Offset(i);
                if (p==0) return fallback;
                return m.Int(p+12) switch {
                    0 => m.Float(p+16),
                    2 => Variation(m.Float(p+16),m.Float(p+20),(float)rng.NextDouble()),
                    _ => fallback
                };
            }
            int count=Mathf.Clamp(Mathf.FloorToInt(Curve(4,1)+(float)rng.NextDouble()),1,8);
            var particles=new Particle[count];
            for (int i=0;i<count;i++)
                particles[i]=new Particle {
                    Origin=Point(m,origin,rng), Velocity=Point(m,Offset(6),rng),
                    Axis=Point(m,Offset(8),rng), Angle=Curve(9,0)*Mathf.Rad2Deg,
                    Life=Mathf.Clamp(Curve(13,.5f),.08f,2.5f)
                };
            return particles;
        }

        internal static void SystemAt(Data m, int root, int depth, List<Layer> layers,
            bool placed = false, Vector3 offset = default)
        {
            Data.Check(depth <= 4 && m.U16(root+4) == 3, "KSEF system");
            m.Range(root,1,m.Int(root));
            int count = m.Int(root+300), list = checked(root + m.Int(root+316));
            m.Range(list,4,count);
            Data.Check(count <= 64, "KSEF spawn count");
            var origins=new Dictionary<int,int>();
            int emitters=m.Int(root+296), emitterList=checked(root+m.Int(root+312));
            Data.Check((uint)emitters<=64,"KSEF emitter count");
            m.Range(emitterList,4,emitters);
            for (int i=0;i<emitters;i++)
            {
                int owner=checked(root+m.Int(emitterList+4*i));
                int size=m.Int(owner+16), targets=checked(owner+m.Int(owner+20));
                Data.Check((uint)size<=64,"KSEF emitter slots");
                m.Range(targets,4,size);
                for (int j=0;j<size;j++)
                    origins[checked(owner+m.Int(targets+4*j))]=checked(owner+m.Int(owner+8));
            }
            for (int i=0; i<count; ++i)
            {
                int spawn = checked(root + m.Int(list+4*i));
                int child = checked(spawn + m.Int(spawn+8));
                m.Range(child,1,m.Int(child));
                origins.TryGetValue(spawn,out int origin);
                if (m.U16(child+4) == 3)
                {
                    // In 242 the outer system emits each brazier at a fixed
                    // point. Its translation lives in the emitter, not its child.
                    Vector3 pivot = offset;
                    if (placed && origin != 0 && m.Int(origin+4)==10)
                        pivot += m.Vec(origin+64);
                    SystemAt(m,child,depth+1,layers,placed,pivot);
                    continue;
                }
                int p = checked(child + m.Int(child+20));
                int color = p + (m.U16(child+4) == 6 ? 112 : 32);
                Data.Check(layers.Count < 96, "KSEF layers");
                // 46D670 patches the frame table in place. On disk the count
                // is at +12 and the four UV coordinates start at +16.
                bool strip = m.U16(child+4)==6;
                int table = checked(child+m.Int(child+(strip ? 316 : 272)));
                int n = m.Int(table+12);
                // 173 also uses mode 3. Keep the authored UVs, preview its initial frame.
                Data.Check(n>0 && n<=64 && (uint)m.Int(table)<=3 && m.Float(table+8)>=0, "KSEF UV");
                var frames = new Vector4[n];
                for (int j=0;j<n;j++)
                {
                    int k = table+16*(j+1);
                    frames[j] = new Vector4(m.Float(k),m.Float(k+4),m.Float(k+8),m.Float(k+12));
                }
                if (strip) Data.Check(m.U16(child+306)==35 && m.Float(child+308)>.001f, "KSEF trail");
                var particles = Emit(m,spawn,origin);
                if (placed)
                {
                    // The upright flame templates have a local displacement
                    // at item field 15 (+192 or +256). Other layers omit it.
                    int field = m.U16(child+124);
                    Vector3 center = offset;
                    if (m.U16(p+16)==3 && field != 0xffff)
                    {
                        Data.Check(field+12 <= m.Int(p), "KSEF local offset");
                        center += m.Vec(checked(p+field));
                    }
                    for (int j=0; j<particles.Length; ++j) particles[j].Origin += center;
                }
                layers.Add(new Layer {
                    Frames=frames, Mode=m.Int(table), Rate=m.Float(table+8),
                    Samples=strip ? m.U16(child+306) : 0, Interval=strip ? m.Float(child+308) : 0,
                    Fade=strip ? m.Float(child+312) : 0,
                    Image=m.U16(p+24), Type=m.U16(p+16), Blend=m.Byte(p+20),
                    Width=m.Float(p+36), Height=m.Float(p+40),
                    Particles=particles,
                    Color=new Color32(m.Byte(color+2),m.Byte(color+1),m.Byte(color),m.Byte(color+3))
                });
            }
        }
    }

    // Bounded billboard renderer. Particle spread and envelopes are Unity-side
    // approximations, separate from the game RNG and the combat clock.
    internal sealed partial class San11Bursts : System.IDisposable
    {
        struct Burst
        {
            public int Id, Side;
            public Vector3 Position;
            public Quaternion Rotation;
            public float Age;
        }
        // Reserve the first slots (and the procedural draw budget) for combat.
        // Each of six mounts can have two 31-frame strides of dust in flight.
        // Keep both riders' sustained 215 handles out of the burst ring. Each
        // new second of the menu background would otherwise evict an aura.
        const int BurstSlots = 12, ActionSlots = BurstSlots + 2, DustSlots = 6 * 4 * 2;
        readonly Burst[] active;
        readonly int hoofEffect;
        int cursor, dustCursor;
        readonly Dictionary<int,List<San11Effects.Layer>> definitions;
        readonly Dictionary<int,Texture2D> textures = new Dictionary<int,Texture2D>();
        readonly Mesh quad;
        readonly Material material;
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        static readonly int Map = Shader.PropertyToID("_MainTex");
        static readonly int Matrix = Shader.PropertyToID("_ModelToClip");
        static readonly int Tint = Shader.PropertyToID("_Tint");
        static readonly int Frame = Shader.PropertyToID("_Frame");
        readonly List<San11Trail> trails = new List<San11Trail>();
        readonly San11DuelEffects samples;
        readonly EffectOverrides edits = new();

        public San11Bursts(San11Effects bank, Material material, int hoofEffect = 0)
        {
            this.material = material;
            definitions = bank.Definitions;
            this.hoofEffect = hoofEffect;
            // The two stages are mutually exclusive. Give each moving platform
            // a persistent emitter outside the ring of short-lived impacts.
            int extra = definitions.ContainsKey(226) ? 2 : (hoofEffect == 0 ? 0 : DustSlots);
            active = new Burst[ActionSlots + extra];
            try
            {
                foreach (var pair in bank.Textures)
                {
                    var image = pair.Value;
                    var tex = new Texture2D(image.w,image.h,TextureFormat.RGBA32,false);
                    textures.Add(pair.Key,tex);
                    tex.wrapMode = TextureWrapMode.Clamp;
                    tex.SetPixels32(image.pixels);
                    tex.Apply(false,true);
                }
                quad = new Mesh { name = "KSEF quad" };
                quad.vertices = new[] {new Vector3(-.5f,-.5f), new Vector3(.5f,-.5f), new Vector3(.5f,.5f), new Vector3(-.5f,.5f)};
                quad.uv = new[] {Vector2.up,Vector2.one,Vector2.right,Vector2.zero};
                quad.colors = new[] {Color.white,Color.white,Color.white,Color.white};
                quad.triangles = new[] {0,1,2,0,2,3};
                quad.UploadMeshData(true);
                samples = new San11DuelEffects(bank);
                if (definitions.TryGetValue(197,out var strips))
                {
                    for (int side=0;side<2;side++)
                        foreach (var layer in strips)
                            if (layer.Type==6) trails.Add(new San11Trail(side,layer));
                }
            }
            catch { Dispose(); throw; }
        }

        public void Spawn(int id, Vector3 position) => Spawn(id, position, Quaternion.identity);

        public void Spawn(int id, Vector3 position, Quaternion rotation, float age = 0, int side = 0)
        {
            if (!definitions.ContainsKey(id)) return;
            active[cursor] = new Burst {Id=id,Side=side,Position=position,Rotation=rotation,Age=age};
            cursor = (cursor+1)%BurstSlots;
        }

        public void SpecialAura(int side, Vector3 position, Quaternion rotation, float age)
        {
            active[BurstSlots+side] = new Burst { Id=215, Side=side, Position=position, Rotation=rotation, Age=age };
        }

        public void TrackPlatform(int side,int id,Vector3 position,float age)
        {
            active[ActionSlots+side] = new Burst { Id=id, Position=position, Rotation=Quaternion.identity, Age=age };
        }

        internal bool HasDust => hoofEffect != 0 && System.Array.FindIndex(active,ActionSlots,b => b.Id != 0) >= 0;
        internal bool HasEffect(int id)
        {
            foreach (var burst in active)
                if (burst.Id == id) return true;
            return false;
        }

        public void EndSpecialMenu(bool cancel)
        {
            for (int i=0; i<ActionSlots; i++)
            {
                int id = active[i].Id;
                // 4FF500 stops 215 immediately. Keep the particles already
                // emitted by 205 during the cut to the rider's wind-up.
                if (id == 215 || (cancel && (id == 205 || id == 213 || id == 214)))
                    active[i] = default;
            }
        }

        public void ClearDust()
        {
            System.Array.Clear(active,ActionSlots,active.Length-ActionSlots);
            dustCursor = 0;
        }

        // 4FCE90 / 838D08 / 8387E0. Emit once on entering each contact
        // window (4..6, 9..11, 20..22, 28..30), independent of display FPS.
        // 505500 plays command 135 once before looping command 132.
        public void Hooves(float from, float to, int startFrames, int loopFrames,
            Vector3 position, Quaternion rotation, Vector3 rewindPerFrame)
        {
            if (hoofEffect == 0 || to <= from) return;
            // KSEF 192 and 217 end at tick 56. Bound catch-up after a stall.
            int first = Mathf.Max(Mathf.FloorToInt(from)+1,Mathf.FloorToInt(to)-56);
            for (int tick=first; tick<=to; tick++)
            {
                int frame = tick < startFrames ? tick : (tick-startFrames) % loopFrames;
                if (frame != 4 && frame != 9 && frame != 20 && frame != 28) continue;
                var offset = new Vector3(frame == 4 || frame == 20 ? 20 : -20,0,frame < 20 ? 0 : -150);
                float lag = to-tick;
                active[ActionSlots+dustCursor] = new Burst {
                    Id = hoofEffect, Age = lag/60, Rotation = rotation,
                    Position = position + rotation*offset + rewindPerFrame*lag
                };
                dustCursor = (dustCursor+1)%DustSlots;
            }
        }

        public void Weapon(int side, Matrix4x4 joint, bool swing)
        {
            foreach (var trail in trails)
                if (trail.Side==side) trail.Track(joint,swing);
        }

        // Advance existing particles before processing this frame's contact keys.
        // A newly crossed key already carries the elapsed fraction of this frame.
        public void Advance(float dt, float groundTravel = 0)
        {
            for (int i=0;i<active.Length;i++)
            {
                if (active[i].Id == 0) continue;
                active[i].Age += dt;
                if (i >= ActionSlots) active[i].Position.x += groundTravel;
            }
        }

        public void Draw(CommandBuffer cmd, Matrix4x4 vp, San11Camera camera, float dt)
        {
            var billboard = Quaternion.LookRotation(camera.Eye-camera.Target,Vector3.up);
            foreach (var trail in trails)
            {
                if (!trail.Update(dt)) continue;
                var layer = trail.Layer;
                block.SetTexture(Map,textures[layer.Image]);
                block.SetVector(Frame,layer.Frames[0]);
                block.SetColor(Tint,layer.Color);
                block.SetMatrix(Matrix,vp);
                cmd.DrawMesh(trail.Mesh, Matrix4x4.identity,material,0,layer.Blend==1?3:2,block);
            }
            int budget = Application.isMobilePlatform ? 64 : 144;
            for (int i=0; i<active.Length; ++i)
            {
                ref Burst b = ref active[i];
                if (b.Id == 0) continue;
                bool held = i >= BurstSlots && i < ActionSlots;
                float age = b.Age;
                var edit = edits.Get(b.Id);
                if (edit != null)
                {
                    if (held && edit.Design.Duration > 0) age = Mathf.Repeat(age,edit.Design.Duration);
                    if (age >= edit.Design.Duration) b.Id = 0;
                    else edit.Draw(age,b.Position,b.Rotation,billboard,1,cmd,vp,material);
                    continue;
                }
                // 215 has no tail after handle release. Loop its steady second
                // even when the first draw comes after a long frame.
                if (held && age >= 2) age = 1 + Mathf.Repeat(age,1);
                if (samples != null && samples.Append(b.Id,age,b.Position,b.Rotation,billboard,out bool finished,b.Side))
                {
                    if (finished) b.Id = 0;
                    continue;
                }
                bool expired = true;
                foreach (var layer in definitions[b.Id])
                {
                    if (layer.Type==6) continue;
                    for (int j=0; j<layer.Particles.Length; j++)
                    {
                        var particle=layer.Particles[j];
                        float t = age / particle.Life;
                        if (t>=1) continue;
                        expired = false;
                        if (budget <= 0) continue;
                        budget--;
                        Vector3 center=b.Position+b.Rotation*(particle.Origin+particle.Velocity*age);
                        Quaternion facing=billboard;
                        if (layer.Type==1) facing*=Quaternion.AngleAxis(particle.Angle,Vector3.forward);
                        if (layer.Type==2 || layer.Type==3)
                        {
                            facing=b.Rotation*(particle.Axis.sqrMagnitude>0 ? Quaternion.AngleAxis(particle.Angle,particle.Axis) : Quaternion.identity);
                            if (layer.Type==3)
                            {
                                Vector3 axis=facing*Vector3.up;
                                Vector3 normal=Vector3.ProjectOnPlane(camera.Eye-center,axis);
                                if (normal.sqrMagnitude>.0001f) facing=Quaternion.LookRotation(normal,axis);
                            }
                        }
                        var scale = new Vector3(layer.Width,layer.Height,1)*(.62f + .55f*t);
                        var mat = Matrix4x4.TRS(center,facing,scale);
                        Color tint = layer.Color;
                        tint.a *= (1-t)*(1-t) * (layer.Blend == 1 ? .48f : .75f);
                        block.SetTexture(Map,textures[layer.Image]);
                        block.SetVector(Frame,layer.Frame(age,t,j));
                        block.SetMatrix(Matrix,vp*mat);
                        block.SetColor(Tint,tint);
                        cmd.DrawMesh(quad, Matrix4x4.identity,material,0,layer.Blend==1?3:2,block);
                    }
                }
                if (expired && held) b.Age = 0;
                else if (expired) b.Id = 0;
            }
            samples?.Flush(cmd,vp,material,textures);
        }

        public void Dispose()
        {
            samples?.Dispose();
            edits.Dispose();
            foreach (var tex in textures.Values) San11Renderer.Free(tex);
            San11Renderer.Free(quad);
            foreach (var trail in trails) San11Renderer.Free(trail.Mesh);
        }
    }
}
