using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sango.Core.San11
{
    // Editable layers are a Unity projection of KSEF templates. The unchanged
    // game still uses its sampled particles and live weapon joints.
    internal sealed class EffectPlayback : IDisposable
    {
        readonly List<San11Effects.Layer> sources;
        Texture2D[] images;
        Dictionary<string,Texture2D> textures=new();
        readonly Mesh quad;
        readonly MaterialPropertyBlock props = new();
        Material alpha, add;
        internal const string CascadeFogKeyword = "SANGO_CASCADE_FOG";
        bool cascadeFog;
        int worldFrame=-1, worldRemaining;
        static readonly int Frame = Shader.PropertyToID("_Frame"), Map = Shader.PropertyToID("_MainTex"),
            Matrix = Shader.PropertyToID("_ModelToClip"), Tint = Shader.PropertyToID("_Tint");
        internal EffectDesign Design { get; private set; }
        internal Texture2D Image(int index) => images[index];

        internal EffectPlayback(EffectLibrary bank, EffectDesign doc, List<San11Effects.Layer> original,
            Dictionary<string,byte[]> pending = null,bool repair=false)
        {
            sources=original;
            try
            {
                Rebind(bank,doc,pending,repair);
                quad=new Mesh { name="Editable FX" };
                quad.vertices=new[] { new Vector3(-.5f,-.5f), new Vector3(.5f,-.5f), new Vector3(.5f,.5f), new Vector3(-.5f,.5f) };
                quad.uv=new[] { Vector2.up,Vector2.one,Vector2.right,Vector2.zero };
                quad.colors=new[] { Color.white,Color.white,Color.white,Color.white };
                quad.triangles=new[] { 0,1,2,0,2,3 };
                quad.UploadMeshData(true);
            }
            catch { Dispose(); throw; }
        }

        static void ReleaseExcept(Dictionary<string,Texture2D> from,Dictionary<string,Texture2D> keep)
        {
            foreach (var pair in from)
                if (pair.Value && pair.Value!=Texture2D.whiteTexture &&
                    (keep==null || !keep.TryGetValue(pair.Key,out var next) || next!=pair.Value))
                    San11Renderer.Free(pair.Value);
        }

        // Build a new mapping first. If validation or allocation fails, the
        // previous textures and draw state remain owned by the current edit.
        internal void Rebind(EffectLibrary bank, EffectDesign doc, Dictionary<string,byte[]> pending,bool repair)
        {
            doc.Validate(doc.key,sources.Count);
            Data.Check(Design==null || Design.key==doc.key,"不能跨作品复用图集");
            var next=new Texture2D[doc.layers.Count];
            var used=new Dictionary<string,Texture2D>();
            long pixels=0;
            try
            {
                for (int i=0;i<next.Length;i++)
                {
                    var l=doc.layers[i];
                    string key=string.IsNullOrEmpty(l.png) ? l.image.ToString() : l.png;
                    if (!used.TryGetValue(key,out var texture))
                    {
                        if (!textures.TryGetValue(key,out texture) || !texture)
                        {
                            try { texture=bank.Texture(doc.key,l,pending); }
                            catch (Exception e) when (repair && (pending==null || !pending.ContainsKey(key)) &&
                                (e is IOException || e is InvalidDataException))
                            {
                                // The editor can still replace a missing asset. Game playback stays strict.
                                texture=null;
                            }
                        }
                        used.Add(key,texture);
                        if (texture) pixels+=(long)texture.width*texture.height;
                        Data.Check(pixels<=16*1024*1024,"贴图总面积超过 1600 万像素，请缩小图片");
                    }
                    next[i]=texture;
                }
            }
            catch { ReleaseExcept(used,textures); throw; }
            ReleaseExcept(textures,used);
            textures=used;
            images=next;
            Design=doc;
        }

        internal static Vector4 UV(EffectDesign.Layer l, San11Effects.Layer source, float age, float t, int j)
        {
            Vector4 uv;
            if (!l.fullImage && l.source>=0) uv=source.Frame(age,t,j);
            else
            {
                int frame=(int)(age*l.fps)%(l.columns*l.rows);
                float dx=1f/l.columns, dy=1f/l.rows, x=(frame%l.columns)*dx, y=(frame/l.columns)*dy;
                uv=new Vector4(x,y,x+dx,y+dy);
            }
            // KSEF/WFTX use top-down rows. Unity decodes imported PNGs bottom-up.
            if (!string.IsNullOrEmpty(l.png)) { uv.y=1-uv.y; uv.w=1-uv.w; }
            return uv;
        }

        // Stateless emitter in the local XY plane. Scrubbing and replay produce
        // identical positions and never advance the simulation's random stream.
        internal static Vector3 Displacement(EffectDesign.Layer l, int j, int count, float seconds)
        {
            float step=count==1 ? 0 : l.spread/(l.spread==360 ? count : count-1);
            float radians=(l.angle+(j-(count-1)*.5f)*step)*Mathf.Deg2Rad;
            float distance=l.launchSpeed*seconds;
            return new Vector3(-Mathf.Sin(radians)*distance,
                Mathf.Cos(radians)*distance-.5f*l.gravity*seconds*seconds,0);
        }

        // Mesh data is copied by Unity, so the scratch buffers can be reused
        // immediately. Submitted meshes must stay distinct until the frame ends.
        readonly List<Mesh> batches=new();
        int batchIndex, batchFrame=-1;
        static readonly Vector3[] positions=new Vector3[32*4];
        static readonly Vector2[] coords=new Vector2[32*4];
        static readonly Color[] colors=new Color[32*4];
        static readonly int[] triangles=MakeIndices();

        static int[] MakeIndices()
        {
            var indices=new int[32*6];
            for (int p=0;p<32;p++)
            {
                int i=p*6,v=p*4;
                indices[i]=indices[i+3]=v;
                indices[i+1]=v+1;
                indices[i+2]=indices[i+4]=v+2;
                indices[i+5]=v+3;
            }
            return indices;
        }

        static void Emit(int i,Vector3 pos,Quaternion rotation,Vector3 size,Vector4 uv,float alpha)
        {
            Vector3 dx=rotation*Vector3.right*(size.x*.5f),dy=rotation*Vector3.up*(size.y*.5f);
            int v=i*4;
            positions[v]=pos-dx-dy;
            positions[v+1]=pos+dx-dy;
            positions[v+2]=pos+dx+dy;
            positions[v+3]=pos-dx+dy;
            coords[v]=new Vector2(uv.x,uv.w);
            coords[v+1]=new Vector2(uv.z,uv.w);
            coords[v+2]=new Vector2(uv.z,uv.y);
            coords[v+3]=new Vector2(uv.x,uv.y);
            colors[v]=colors[v+1]=colors[v+2]=colors[v+3]=new Color(1,1,1,alpha);
        }

        void ReserveMeshes(int count)
        {
            while (batches.Count<count)
            {
                var next=new Mesh { name="FX particle layer" };
                next.MarkDynamic();
                batches.Add(next);
            }
        }

        Mesh Upload(int count)
        {
            ReserveMeshes(batchIndex+1);
            var mesh=batches[batchIndex++];
            mesh.Clear();
            mesh.SetVertices(positions,0,count*4);
            mesh.SetUVs(0,coords,0,count*4);
            mesh.SetColors(colors,0,count*4);
            mesh.SetTriangles(triangles,0,count*6,0);
            return mesh;
        }

        void WorldMaterials()
        {
            if (alpha) return;
            var shader=Resources.Load<Shader>("San11EffectWorld");
            alpha=new Material(shader);
            add=new Material(shader);
            add.SetInt("_Dst",(int)BlendMode.One);
        }

        // Allocate off the scrub path. Single-particle layers share the immutable quad.
        internal void PrepareWorld(int simultaneous)
        {
            WorldMaterials();
            int dynamicLayers=0;
            for (int i=0;i<images.Length;i++)
            {
                var layer=Design.layers[i];
                if (!images[i] || layer.hidden) continue;
                int samples=layer.source>=0 ? sources[layer.source].Particles?.Length ?? 1 : 1;
                if ((layer.particles>0 ? layer.particles : samples)>1) ++dynamicLayers;
            }
            ReserveMeshes(Math.Min(Application.isMobilePlatform ? 192 : 512, simultaneous*dynamicLayers));
        }

        // KSEF types 0/1 are billboards. Type 2 retains the emitter basis and
        // type 3 may pivot about its own vertical axis to face the camera.
        internal static Quaternion WorldRotation(int type, San11Effects.Particle particle,
            Quaternion heading, Quaternion facing)
        {
            if (type == 1) return facing * Quaternion.AngleAxis(particle.Angle, Vector3.forward);
            if (type != 2 && type != 3) return facing;
            var basis = particle.Axis.sqrMagnitude > 0
                ? heading * Quaternion.AngleAxis(particle.Angle, particle.Axis) : heading;
            if (type == 2) return basis;
            var up = basis * Vector3.up;
            var normal = Vector3.ProjectOnPlane(facing * Vector3.forward, up);
            return normal.sqrMagnitude > .000001f ? Quaternion.LookRotation(normal, up) : basis;
        }

        internal void Draw(float age, Vector3 origin, Quaternion heading, Quaternion facing, float scale,
            CommandBuffer cmd, Matrix4x4 vp, Material stage, Camera camera = null, int layer = 0, bool clipCascade = false)
        {
            if (age<0) return;
            if (cmd==null)
            {
                layer=Render.MapLayers.TroopVisual(layer);
                WorldMaterials();
                if (cascadeFog != clipCascade)
                {
                    cascadeFog = clipCascade;
                    if (clipCascade) { alpha.EnableKeyword(CascadeFogKeyword); add.EnableKeyword(CascadeFogKeyword); }
                    else { alpha.DisableKeyword(CascadeFogKeyword); add.DisableKeyword(CascadeFogKeyword); }
                }
            }
            // A projectile volley or many marching units can submit the same
            // edit hundreds of times. Bound draw calls per effect per frame.
            bool world=cmd==null && Application.isPlaying;
            if (world && worldFrame!=Time.frameCount)
            {
                worldFrame=Time.frameCount;
                worldRemaining=Application.isMobilePlatform ? 192 : 512;
            }
            if (batchFrame!=Time.frameCount)
            {
                batchFrame=Time.frameCount;
                batchIndex=0;
            }
            int budget=world ? worldRemaining : images.Length;
            for (int i=0; i<images.Length && budget>0; ++i)
            {
                var l=Design.layers[i];
                float seconds=age-l.delay;
                if (!images[i] || l.hidden || seconds<0 || seconds>=l.life) continue;
                var source=l.source>=0 ? sources[l.source] : default;
                // Preserve the flat canvas projection in the layer editor.
                int type = source.Type;
                if (cmd != null && type != 1) type = 0;
                int samples=source.Particles?.Length ?? 1;
                int count=l.particles>0 ? l.particles : samples;
                float longest=.08f;
                for (int j=0; j<samples && l.source>=0; ++j) longest=Mathf.Max(longest,source.Particles[j].Life);
                int visible=0;
                Mesh mesh=quad;
                var mat=Matrix4x4.Translate(origin);
                var frame=new Vector4(0,0,1,1);
                var tint=l.tint;
                for (int j=0; j<count; ++j)
                {
                    var p=l.source>=0 ? source.Particles[j%samples] : default;
                    float t=seconds/l.life;
                    if (l.source>=0) t*=longest/p.Life;
                    if (t>=1) continue;
                    var pos=p.Origin+p.Velocity*(seconds*l.motion)+new Vector3(l.x,l.y,0);
                    if (l.launchSpeed!=0 || l.gravity!=0) pos+=Displacement(l,j,count,seconds);
                    var center=heading*(pos*scale);
                    var basis=WorldRotation(type, p, heading, facing);
                    var rotation=basis*Quaternion.AngleAxis(l.angle+l.spin*seconds,Vector3.forward);
                    var size=new Vector3(l.width,l.height,1)*(scale*(l.source<0 ? 1 : .62f+.55f*t));
                    size*=1+l.growth*t;
                    float opacity=l.source>=0 ? (1-t)*(1-t)*(l.additive ? .48f : .75f) : .5f;
                    var uv=UV(l,source,seconds,t,j);
                    if (count==1)
                    {
                        mat=Matrix4x4.TRS(origin+center,rotation,size);
                        frame=uv;
                        tint.a*=opacity;
                    }
                    else Emit(visible,center,rotation,size,uv,opacity);
                    ++visible;
                }
                if (visible==0) continue;
                if (count>1) mesh=Upload(visible);
                props.SetTexture(Map,images[i]);
                props.SetVector(Frame,frame);
                props.SetColor(Tint,tint);
                if (cmd!=null)
                {
                    props.SetMatrix(Matrix,vp*mat);
                    cmd.DrawMesh(mesh,Matrix4x4.identity,stage,0,l.additive ? 3 : 2,props);
                }
                else Graphics.DrawMesh(mesh,mat,l.additive ? add : alpha,layer,camera,0,props,ShadowCastingMode.Off,false);
                --budget;
            }
            if (world) worldRemaining=budget;
        }

        public void Dispose()
        {
            ReleaseExcept(textures,null);
            textures.Clear();
            foreach (var mesh in batches) San11Renderer.Free(mesh);
            batches.Clear();
            San11Renderer.Free(quad);
            San11Renderer.Free(alpha);
            San11Renderer.Free(add);
        }
    }

    // Check disk once per requested ID, including misses, until the next save.
    internal sealed class EffectOverrides : IDisposable
    {
        readonly Dictionary<(int id,bool direct),(uint revision,EffectPlayback clip)> loaded = new();
        EffectLibrary bank;
        internal EffectOverrides(EffectLibrary library=null) => bank=library;

        internal EffectPlayback Get(int id, bool directPlacement = false)
        {
            uint revision=EffectLibrary.Revision(id);
            var key=(id,directPlacement);
            if (loaded.TryGetValue(key,out var entry))
            {
                if (entry.revision==revision) return entry.clip;
                entry.clip?.Dispose();
            }
            EffectPlayback result=null;
            try
            {
                if (bank!=null || System.IO.Directory.Exists(EffectLibrary.SaveRoot))
                {
                    bank ??= new EffectLibrary();
                    var doc=bank.Load(id);
                    // Directly placed user designs have no game effect to override.
                    if (doc!=null && doc.applied) result=new EffectPlayback(bank,doc,bank.Sources(id,doc));
                }
            }
            catch (Exception e) { Debug.LogWarning($"特效 {id} 使用默认演出，{e.Message}"); }
            loaded[key]=(revision,result);
            return result;
        }

        public void Dispose()
        {
            foreach (var entry in loaded.Values) entry.clip?.Dispose();
            loaded.Clear();
            bank=null;
        }
    }
}
